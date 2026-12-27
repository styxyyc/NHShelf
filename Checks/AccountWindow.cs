using NativeShelf.Bookshelf;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NativeShelf.Core;
using NativeShelf.UI;
namespace NativeChecks;

internal static partial class Program
{
    // All traffic in this window ends at ReviewSource, including the account and destructive confirmation tests.
    static void Answer(Shell shell, string title, string label)
    {
        _ = shell.Dispatcher.InvokeAsync(() =>
        {
            var dialog = Application.Current.Windows.OfType<Window>().Single(w => w.Title == title && w.Owner == shell);
            try { dialog.UpdateLayout(); Click(Find(dialog, label)); }
            catch { dialog.Close(); throw; }
        }, DispatcherPriority.ApplicationIdle);
    }
    static async Task AccountWindow()
    {
        string root = Fresh();
        var mock = new ReviewSource();
        var library = new Shelf(root, mock);
        var session = new Session(library, mock, false);
        var shell = new Shell(session, new(Area.Favorites))
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -16000,
            Top = -16000,
            Width = 1152,
            Height = 736,
            ShowInTaskbar = false,
            ShowActivated = false
        };
        void Choose(string title, string label) => Answer(shell, title, label);
        try
        {
            shell.Show(); await shell.Ready;
            Check(Children<TextBlock>(library).Any(t => t.Text == "连接官网账号"), "guest account guard presented");
            Click(Find(library, "打开设置")); await shell.Ready;
            var key = Children<PasswordBox>(shell.Body).Single();
            await Until(() => key.TranslatePoint(new Point(),shell.Body).Y + key.ActualHeight < shell.Body.ActualHeight);
            var keyPos = key.TranslatePoint(new Point(),shell.Body);
            Check(keyPos.Y > 0 && keyPos.Y + key.ActualHeight < shell.Body.ActualHeight,
                "account entry jumps past themes to the visible key input");
            key.Password = "mock-invalid";
            int beforeTheme = mock.Requests;
            Click(Find(shell.Body,"跳到主题外观"));
            Click(Find(shell.Body,"海雾"));
            Click(Find(shell.Body,"跳到官网账号"));
            Check(ReferenceEquals(key,Children<PasswordBox>(shell.Body).Single()) && key.Password=="mock-invalid" &&
                library.ReadKey()==null && !session.Api.Authorized && library.Books.Appearance==3 && mock.Requests==beforeTheme,
                "switching theme preserves an unsaved account draft without saving or sending it");
            Click(Find(shell.Body, "验证并保存"));
            await Until(() => key.IsEnabled);
            Check(!session.Api.Authorized && library.ReadKey() == null, "invalid simulated key not persisted");
            key.Password = "preview-only";
            Click(Find(shell.Body, "验证并保存"));
            await Until(() => session.Api.Authorized);
            Check(library.ReadKey() == "preview-only", "verified mock key persisted by settings UI");
            shell.Go(new(Area.Detail, Id: 820001)); await shell.Ready;
            Click(Find(shell.Body, "官网收藏"));
            await Until(() => mock.Favorites.Contains(820001) && Children<TextBlock>(shell.Body).Any(t => t.Text == "已收藏"));
            Check(true, "mock add committed by native detail button");
            Choose("取消官网收藏", "取消");
            Click(Find(shell.Body, "已收藏"));
            await Task.Delay(100);
            Check(mock.Favorites.Contains(820001), "declined removal leaves favorite intact");
            Choose("取消官网收藏", "确认移除");
            Click(Find(shell.Body, "已收藏"));
            await Until(() => !mock.Favorites.Contains(820001));
            Check(true, "confirmed removal reaches mock only");
            shell.Go(new(Area.Favorites)); await shell.Ready;
            await Until(()=>!library.Syncing&&library.ShownIds.Length==2);
            Check(!library.ShownIds.Contains(820001), "unified favorites list reflects removal");
            shell.Go(new(Area.Settings)); await shell.Ready;
            Choose("清除本机密钥", "清除"); Click(Find(shell.Body, "清除密钥"));
            await shell.Ready;
            Check(library.ReadKey() == null && !session.Api.Authorized, "settings UI logout");
            shell.Go(new(Area.Detail, Id: 404)); await shell.Ready;
            Check(Children<TextBlock>(shell.Body).Any(t => t.Text.Contains("找不到该资源")), "missing content recovery UI");
        }
        finally
        {
            shell.Close(); await Task.Delay(100);
            Directory.Delete(root, true);
        }
    }
}
