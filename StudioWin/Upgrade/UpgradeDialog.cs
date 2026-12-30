using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Shelf.Upgrade;

internal static class UpgradeDialog
{
    // Invoke after dismissing the settings dialog. The caller owns the session and reloads the profile.
    internal static async Task<UpgradeResult> ShowAsync(FrameworkElement root, string source,
        string dataRoot, int owner, CancellationToken session)
    {
        var service = new UpgradeService(dataRoot,owner,session);
        var plan = await Task.Run(()=>service.Preview(source),session);
        session.ThrowIfCancellationRequested();
        var body = new StackPanel { Spacing=10 };
        void Line(string text) => body.Children.Add(new TextBlock { Text=text,TextWrapping=TextWrapping.Wrap });
        Line(plan.Source);
        Line(plan.Summary);
        foreach (string warning in plan.Warnings.Take(3)) Line(warning);
        if (plan.Warnings.Length > 3) Line($"另有 {plan.Warnings.Length-3} 条提示。");
        var files = new ListView { MaxHeight=190, SelectionMode=ListViewSelectionMode.Multiple,
            ItemsSource=plan.FileCandidates };
        if (plan.FileCandidates.Length>0)
        {
            Line("勾选要加入书库的本机文件。确认后才会读取所选归档并匹配本地进度，原件保留在原位置。");
            var all = new CheckBox { Content="选择全部列出的文件" };
            all.Checked+=(_,_)=>files.SelectAll();
            all.Unchecked+=(_,_)=>files.SelectedItems.Clear();
            body.Children.Add(all);
            body.Children.Add(files);
            var path = new TextBlock { TextWrapping=TextWrapping.Wrap };
            files.SelectionChanged+=(_,e)=>path.Text=e.AddedItems.LastOrDefault()?.ToString() ?? "";
            body.Children.Add(path);
        }
        var dialog = new ContentDialog {
            XamlRoot=root.XamlRoot,RequestedTheme=root.RequestedTheme,Title="从 NHShelf 5.8 导入",
            Content=new ScrollViewer { Content=body },PrimaryButtonText="确认导入",
            CloseButtonText="取消",DefaultButton=ContentDialogButton.Close
        };
        var target=new CheckBox{Content=owner==0?"确认导入到访客书架":"确认导入到当前账号 #"+owner};
        body.Children.Add(target);
        void Update() => dialog.IsPrimaryButtonEnabled = target.IsChecked==true &&
            plan.History+plan.Favorites+plan.Artists+files.SelectedItems.Count > 0;
        target.Checked+=(_,_)=>Update();
        target.Unchecked+=(_,_)=>Update();
        files.SelectionChanged+=(_,_)=>Update();
        Update();
        if (await dialog.ShowAsync()!=ContentDialogResult.Primary) return null;
        session.ThrowIfCancellationRequested();
        var paths = files.SelectedItems.Cast<string>().ToArray();
        return await Task.Run(()=>service.ImportAsync(plan,owner,paths),session);
    }
}
