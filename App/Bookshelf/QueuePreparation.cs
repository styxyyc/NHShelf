namespace NativeShelf.Bookshelf;

internal partial class Shelf
{
    bool MissingNameData(int id)
    {
        if (db.Naming.Edits.TryGetValue(id, out var edit) && !edit.AutomaticAuthor && !edit.AutomaticSeries) return false;
        var item = db.Item(id);
        if (string.IsNullOrWhiteSpace(item.Title) && string.IsNullOrWhiteSpace(item.JP) && string.IsNullOrWhiteSpace(item.Pretty)) return true;
        // A search result may have mapped its language or category already,
        // leaving just the artist tag unresolved. Details include all tags.
        return item.Thumbs.Length == 0 && (item.TagIds.Any(tag => !db.Labels.ContainsKey(tag)) ||
            item.TagIds.Length == 0 && item.Tags.Count == 0 && db.NameFor(id).Author == QueueNames.Unknown);
    }

    void PreviewQueueNames()
    {
        if (QueueBusy || OfflineTask(Feature.Metadata) || shutting) return;
        var batch = db.Queue.ToHashSet();
        _ = Run(Work.Prepare,async ct =>
        {
            await PrepareQueueNames(batch, ct, previewOnly: true);
            int remaining = db.Queue.Count(MissingNameData);
            return remaining == 0 ? "已更新命名预览，未开始下载。" : $"预览已更新，仍有 {remaining} 本资料不全，可逐本修正。";
        });
    }

    // A selection can consist of bare IDs. Fill those before choosing the first
    // job so that an unnumbered volume can see its siblings. No credentials,
    // grants or image requests are used during this step.
    async Task<Dictionary<int, JsonElement>> PrepareQueueNames(HashSet<int> batch, CancellationToken ct, bool previewOnly = false)
    {
        var details = new Dictionary<int, JsonElement>();
        if (!db.SmartNames && !db.AutoOrder || Settings.Offline || Disabled(Feature.Metadata)) return details;
        using var scope=NetworkScope.Enter(Feature.Metadata);
        var ids = db.Queue.Where(id => batch.Contains(id) && MissingNameData(id)).ToHashSet();
        // Scan once rather than enumerating the directory for every unlabelled item.
        if (ids.Count > 0 && Directory.Exists(db.Folder))
            foreach (string file in Directory.EnumerateFiles(db.Folder, "*.cbz"))
            {
                ct.ThrowIfCancellationRequested();
                if (QueueFiles.Identify(file, out int id, out _) && ids.Contains(id) && new FileInfo(file).Length > 22)
                    ids.Remove(id);
            }
        var missingTags = ids.Where(id => db.Item(id) is { Thumbs.Length: 0 } m &&
            m.TagIds.Any(n => !db.Labels.ContainsKey(n))).ToArray();
        int updated = 0;
        try
        {
            if (missingTags.Length > 0)
            {
                await engine.Tags(db, missingTags, (n, count) => Progress($"正在补全作者标签  {n} / {count}"), ct);
                updated += missingTags.Length;
            }
            var gaps = ids.Where(MissingNameData).ToArray();
            int done = 0;
            int pagesRemaining = previewOnly ? 0 : 10000;
            foreach (int id in gaps)
            {
                ct.ThrowIfCancellationRequested();
                Progress($"正在补全命名资料  {++done} / {gaps.Length}");
                try
                {
                    var data = await engine.PublicCatalog("galleries/" + id, ct);
                    ct.ThrowIfCancellationRequested();
                    if (!data.TryGetProperty("id", out var value) || !value.TryGetInt32(out var found) || id != found) continue;
                    db.Read(data);
                    // A bounded cache avoids a second details request for page
                    // fallback. Title-only previews never retain page manifests.
                    if (pagesRemaining > 0 && data.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array &&
                        data.TryGetProperty("num_pages", out var count) && count.TryGetInt32(out int n) &&
                        pages.GetArrayLength() == n && n > 0 && n <= pagesRemaining)
                    {
                        details[id] = data;
                        pagesRemaining -= n;
                    }
                    if (++updated % 20 == 0) Save();
                }
                catch (Exception e) when (e is CatalogMissing or CatalogFormatError or JsonException or InvalidOperationException or KeyNotFoundException)
                { /* Optional metadata. The actual download will verify this identifier. */ }
            }
        }
        catch (UserError error) when (!previewOnly && error.Kind==ErrorKind.Offline && Disabled(Feature.Metadata))
        {
            Note("已停止补全资料，按现有名称继续下载。");
        }
        catch (Exception e) when (e is CatalogFormatError or CatalogMissing or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            // Some package-only entries have no public detail object.
            Note("命名资料不完整，已使用现有资料。");
        }
        ct.ThrowIfCancellationRequested();
        bool sorted = db.PlanQueue();
        if (updated > 0 || sorted) Save();
        return details;
    }
}
