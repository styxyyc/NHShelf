import Foundation
#if canImport(NHShelf)
@testable import NHShelf
#endif

extension Checks {
    static func recovery() async throws {
        try check(Profile(key:"demo")?.libraryName == "演示书库" && Profile(key:"guest")?.libraryName == "访客书库" &&
                  Profile(key:"account-32")?.libraryName == "账号 32" && Profile(key:"account-032") == nil &&
                  Profile(key:"account-0") == nil && Profile(key:"unknown") == nil,
                  "display the verified library name without accepting ambiguous profile identifiers")
        let fm = FileManager.default
        let temp = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? fm.removeItem(at: temp) }
        let paths = Paths(profile: .guest, sandbox: temp)
        let disk = DiskShelf(paths: paths)
        var library = try await disk.open(demo: false)
        let source = temp.appendingPathComponent("潮汐.cbz")
        try ComicArchive.write(to: source, count: 4) { (try paths.samples.data($0+3), "png") }
        let card = try await LocalBooks(paths: paths).installArchive(source).card
        library.update(card) {
            $0.downloaded = true
            $0.bookmarks = [1,3]
            $0.pinnedAt = Date()
            $0.preset = ReaderSettings()
        }
        library.record(card, page: 3)
        library.markFavorite(card, true)
        let reference = Card(id: .site(2), title: "海边", cover: .bundled(0), pageCount: 9)
        library.update(reference) { $0.downloaded = true; $0.hiddenFromContinue = true }
        library.versions.join(card.id,reference.id)
        library.bookLists = [BookList(title: "海边", items: [card.id])]
        let tag = Tag(id: 122, type: "artist", name: "sea")
        library.follows = [FollowRule(tags: [tag])]
        try await disk.enableBackup(key: nil)
        try await disk.save(library, revision: 1)
        let code = try await disk.recoveryCode()
        let index = try Data(contentsOf: paths.portable)
        let file = paths.imports.appendingPathComponent(Paths.copyName(card))
        let original = try Data(contentsOf: file)
        let audit = try await BackupAudit.verify(folder: paths.documents, code: code)
        try check(audit.valid && !audit.legacy && audit.summary.works == 2 && audit.summary.imports == 1 &&
                  audit.summary.favorites == 1 && audit.summary.marks == 2 && audit.verifiedImports == 1, "verified encrypted inventory")
        try check(try Data(contentsOf: paths.portable) == index && Data(contentsOf: file) == original, "verification is read only")
        do {
            _ = try await BackupAudit.verify(folder: paths.documents, code: Data(repeating: 11,count: 32).base64EncodedString())
            throw CheckFailure(description: "incorrect code")
        } catch ShelfError.badBackup {}
        do {
            _ = try await BackupAudit.verify(folder: temp.appendingPathComponent("权限已失效"), code: code)
            throw CheckFailure(description: "directory not accessible")
        } catch ShelfError.folderAccess {}
        var corrupted = original
        corrupted[90] ^= 1
        try corrupted.write(to: file,options: .atomic)
        let damaged = try await BackupAudit.verify(folder: paths.documents,code: code)
        try check(!damaged.valid && damaged.damaged == 1, "same size, different bytes")
        try fm.removeItem(at: file)
        disk.privacy.set(true)
        do {
            try await LocalBooks(paths: paths).copyExistingImports(library,permission:disk.privacy)
            throw CheckFailure(description: "private startup republished a visible backup")
        } catch is CancellationError {}
        disk.privacy.set(false)
        try check(!fm.fileExists(atPath:file.path),"an automatic backup copy must not appear during private reading")
        let missing = try await BackupAudit.verify(folder: paths.documents,code: code)
        try check(!missing.valid && missing.missing == 1, "missing archive")
        let stub = paths.imports.appendingPathComponent("." + file.lastPathComponent + ".icloud")
        try Data().write(to: stub)
        let cloud = try await BackupAudit.verify(folder: paths.documents, code: code)
        try check(!cloud.valid && cloud.pending == 1, "cloud-only content must not report success")
        try fm.removeItem(at: stub)
        var updated = library
        updated.record(card,page: 4)
        try await disk.save(updated,revision: 2,strictBackup: false)
        let saved = try JSONDecoder().decode(Library.self,from: Data(contentsOf: paths.snapshot))
        let issue = await disk.backupIssue
        try check(try issue != nil && saved[card.id]?.page == 4 && Data(contentsOf: paths.portable) == index,
                  "missing Files copy reports an issue without blocking the local snapshot or overwriting a backup")
        var failed = false
        do { try await disk.save(updated,revision: 3) }
        catch { failed = true }
        try check(failed,"manual backup surfaces a missing archive")
        let destination = temp.appendingPathComponent("new")
        let local = Paths(profile: .guest,sandbox: destination)
        let old = DiskShelf(paths: local)
        var prior = try await old.open(demo: false)
        prior.record(reference,page: 7)
        try await old.enableBackup(key: nil)
        try await old.save(prior,revision: 1)
        let oldIndex = try Data(contentsOf: local.snapshot)
        let oldBackup = try Data(contentsOf: local.portable)
        let oldKey = try await old.recoveryCode()
        do {
            _ = try await RecoveryPlan.prepare(folder: paths.documents,code: code,sandbox: destination)
            throw CheckFailure(description: "incomplete archive accepted")
        } catch ShelfError.incompleteBackup {}
        try original.write(to: file)
        try await disk.save(library, revision: 4)
        let recoveredIssue = await disk.backupIssue
        try check(recoveredIssue == nil,"successful backup clears prior error")
        do {
            _ = try await RecoveryPlan.prepare(folder: paths.documents,code: code,sandbox: destination,available: 1000)
            throw CheckFailure(description: "no space")
        } catch ShelfError.insufficientSpace {}
        let plan = try await RecoveryPlan.prepare(folder: paths.documents,code: code,sandbox: destination)
        try check(plan.redownload == 1 && plan.previous.works == 1 && plan.audit.valid,
                  "preview remote redownload and affected records")
        try check(try Data(contentsOf: local.snapshot) == oldIndex && !fm.fileExists(atPath: local.book(card.id).path),
                  "staging has no visible side effects")
        do {
            _ = try await plan.commit { throw ShelfError.keychain }
            throw CheckFailure(description: "simulated identity transaction failure")
        } catch ShelfError.keychain {}
        try check(try Data(contentsOf: local.snapshot) == oldIndex && Data(contentsOf: local.portable) == oldBackup &&
                  !fm.fileExists(atPath: local.book(card.id).path), "rollback after staging and file swap")
        do {
            _ = try await plan.commit()
            throw CheckFailure(description:"a failed transaction must require a new preview before another swap")
        } catch ShelfError.changedBackup {}
        try check(try Data(contentsOf:local.snapshot) == oldIndex && Data(contentsOf:local.portable) == oldBackup,
                  "a consumed plan cannot touch restored files again")
        let probe = DiskShelf(paths: local)
        try await probe.enableBackup(key: nil)
        try check(try await probe.recoveryCode() == oldKey, "key rollback")
        // Interrupt between moving aside the original snapshot and
        // installing the new one. The next open must finish recovery.
        let locationFile = local.root.appendingPathComponent("BackupLocation.plist")
        let location = BackupLocation(name: "合成备份",bookmark: Data([0,1,2]))
        try PropertyListEncoder().encode(location).write(to: locationFile)
        let journal = try RecoveryJournal(paths: local,targets: [.snapshot,.key,.connection])
        _ = journal
        let pending = RecoveryJournal.pending(local)
        try fm.moveItem(at: local.snapshot, to: pending.appendingPathComponent("0"))
        try Data("interrupted".utf8).write(to: local.snapshot)
        try fm.moveItem(at: locationFile,to: pending.appendingPathComponent("2"))
        let interrupted = DiskShelf(paths: local)
        let resumed = try await interrupted.open(demo: false)
        try check(try resumed[reference.id]?.page == 7 && Data(contentsOf: local.snapshot) == oldIndex &&
                  !fm.fileExists(atPath: pending.path), "interrupted replacement rolls back before open")
        let destinationName = await interrupted.backup.location?.name
        try check(destinationName == "合成备份","recovered backup destination is active on the very first launch")
        let stale = try await RecoveryPlan.prepare(folder: paths.documents,code: code,sandbox: destination)
        var revised = prior
        revised.record(reference,page: 2)
        try await old.save(revised,revision: 2)
        do {
            _ = try await stale.commit()
            throw CheckFailure(description: "a stale preview cannot replace newer local edits")
        } catch ShelfError.changedBackup {}
        let pendingQueue = try await RecoveryPlan.prepare(folder: paths.documents,code: code,sandbox: destination)
        revised.transfers = [Transfer(card: reference,state: .paused)]
        revised.explore.options.variety += 1
        try await old.save(revised,revision: 3)
        do {
            _ = try await pendingQueue.commit()
            throw CheckFailure(description: "new queue and preferences lost after preview")
        } catch ShelfError.changedBackup {}
        let ready = try await RecoveryPlan.prepare(folder: paths.documents,code: code,sandbox: destination)
        let final = try await ready.commit()
        let reopened = try await DiskShelf(paths: local).open(demo: false)
        try check(try local.localBook(card.id).pages.count == 4 && reopened[card.id]?.page == 3 &&
                  final[card.id]?.bookmarks == [1,3] && reopened[card.id]?.favorite == true &&
                  reopened[reference.id]?.downloaded == false, "isolated restoration with real pages")
        try check(reopened.bookLists == library.bookLists && reopened.follows == library.follows &&
                  reopened.versions.related(card.id,reference.id) && reopened[card.id]?.preset != nil &&
                  reopened[card.id]?.pinnedAt != nil && reopened[reference.id]?.hiddenFromContinue == true,
                  "new preferences, mappings and lists survive restoration")
        let migrated = try await PortableShelf.load(folder: paths.documents,code: code)
        let legacy = PortableShelf(profile: migrated.profile, library: migrated.library, options: migrated.options,credential: nil)
        try legacy.seal(using: Data(base64Encoded: code)!).write(to: paths.portable)
        let checked = try await BackupAudit.verify(folder: paths.documents,code: code)
        try check(checked.legacy && checked.valid && checked.verifiedImports == 1, "prior format CRC and image readability")
    }
}

