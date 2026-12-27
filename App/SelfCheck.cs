using NativeShelf.UI;
using System.Net.Http.Json;

namespace NativeShelf;

// Installed-file smoke check. No production profile or remote network is used.
internal static class SelfCheck
{
    public static int Run(bool withTray=false)
    {
        // In a packaged build also verify the DLL alongside the published
        // executable. This probe runs only in an explicit self-check.
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"nhshelf_pixels.dll")) &&
           Environment.GetEnvironmentVariable("NHSHELF_DISABLE_NATIVE")!="1" &&
           !PageDecoder.NativeAvailable)return 76;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 1;
        var root = Directory.CreateTempSubdirectory("NHNativeSmoke-").FullName;
        app.DispatcherUnhandledException += (_, args) => { args.Handled = true; app.Shutdown(90); };
        app.Startup += async (_, _) =>
        {
            Shell? shell = null;
            try
            {
                var source = new ReviewSource();
                var library = new Bookshelf.Shelf(root, source, true);
                if(withTray)library.Books.Tray=true;
                using var instance = new Session(library, source, true);
                shell = new Shell(instance)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -20000,
                    Top = -20000,
                    Width = 1000,
                    Height = 670,
                    Opacity = 0,
                    ShowInTaskbar = false,
                    ShowActivated = false
                };
                code = 2; shell.Show(); await shell.Ready;
                if (shell.displayed.Length != 24 || shell.activeTiles?.Active is not > 0) return;
                code=31;
                if(shell.Hover is not {} hovers)return;
                hovers.Focus(true);
                for(int i=0;i<100&&hovers.Buffer.View.Length==0;i++)await Task.Delay(40);
                // An idle shelf must stay quiet. Exercise the same routed mouse
                // event as a real user, including the dwell and floating strip.
                if(hovers.Buffer.View.Length==0)return;
                await Task.Delay(900);
                if(hovers.Buffer.Count!=0||hovers.Buffer.InFlight!=0)return;
                code=34;
                string expected="封面预览 "+hovers.Buffer.View[0];
                Grid? FindCover(DependencyObject node)
                {
                    if(node is Grid hit&&System.Windows.Automation.AutomationProperties.GetName(hit)==expected)return hit;
                    for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                        if(FindCover(VisualTreeHelper.GetChild(node,i)) is {} child)return child;
                    return null;
                }
                var cover=FindCover(shell.Body);
                if(cover==null)return;
                cover.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});
                for(int i=0;i<160&&hovers.Pages.Length<3;i++)await Task.Delay(40);
                if(hovers.Pages.Distinct().Count()!=3||hovers.Buffer.Count!=3||library.Books.Visits.Count!=0)return;
                cover.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseLeaveEvent});
                if(hovers.Playing!=0||hovers.Pages.Length!=0||hovers.Buffer.Count!=3)return;
                // Exercise the actual embedded scene resources in the
                // self-contained EXE, using only the temporary demo library.
                code = 65;
                foreach (int style in new[] { Design.Night,Design.Sea })
                {
                    shell.Go(new(Area.Settings)); await shell.Ready;
                    if (!library.ChooseAppearance(appearance:style)) return;
                    shell.Go(new(Area.Latest)); await shell.Ready;
                    if (shell.activeTiles?.HeaderHeight is not > 0 || shell.displayed.Length != 24 ||
                        Scenes.Image(style,false).PixelWidth < 1000 || Design.StyleId != style) return;
                }
                code = 3; shell.Go(new(Area.Reader, Id: 820001, Page: 3)); await shell.Ready;
                for (int i = 0; i < 200 && library.Find(820001)?.Page != 3; i++) await Task.Delay(50);
                if (shell.Reader is not { Displayed: true, Page: 3 } || library.Find(820001)?.Page != 3) return;
                code = 4; shell.Go(new(Area.Collection)); await shell.Ready;
                // Opening the collection already reads the official feed.
                for (int i = 0; i < 200 && (library.Busy || library.ShownIds.Length != 2);i++) await Task.Delay(40);
                if (library.Busy || !library.ShownIds.SequenceEqual(source.Favorites)) return;
                code=32;
                if(hovers.Buffer.Bytes!=0)return;
                shell.ToggleFollow(new(6,"artist","tide press"));
                for(int i=0;i<120&&library.Books.Tracking.Artists[6].Latest.Length==0;i++)await Task.Delay(50);
                if(library.Books.Tracking.Artists[6].Latest.Length==0)return;
                code=33;
                shell.Go(new(Area.Completion));await shell.Ready;
                shell.CheckUpdates(Area.Completion);await shell.TrackingJob;
                if(!shell.Overview.Any(p=>p.Seed.Id==820003&&p.Needed.Any(h=>h.Id==820027)))return;
                shell.Go(new(Area.Series,Id:820003));await shell.Ready;
                if(!library.Books.Tracking.Reports.TryGetValue(820003,out var report)||report.Matches.Length<4)return;
                code = 5; library.ToggleSelection(ReviewSource.Sample(820003));
                if (library.SelectedCount!=1 || library.EnqueueSelection()!=1 || library.SelectedCount!=0) return;
                shell.Go(new(Area.Queue)); await shell.Ready;
                for (int i=0; i<100 && library.CurrentTiles?.Active!=1; i++) await Task.Delay(25);
                if (!library.InQueue(820003) || library.CurrentTiles?.Active!=1 || library.Busy) return;
                code = 6; shell.Go(new(Area.Explore)); await shell.Ready;
                for (int i=0; i<400 && (library.QueueLoading || library.Offered<1); i++) await Task.Delay(40);
                int offered=library.Offered;
                if (offered<1 || library.Busy || library.QueueLoading || source.Favorites.Contains(offered)) return;
                code = 7;
                if (await library.ChangeFavorite(offered,true) is not { Favorited:true } ||
                    !source.Favorites.Contains(offered) || !library.Books.Explore.FavoriteLikes.ContainsKey(offered)) return;
                code=51;
                var archive=Path.Combine(root,"单文件 验收, 本机.zip");
                using(var zip=System.IO.Compression.ZipFile.Open(archive,System.IO.Compression.ZipArchiveMode.Create))
                using(var page=zip.CreateEntry("001.png").Open())page.Write(ReviewArt.Draw(820001,1,true));
                await shell.OpenLocalFiles([archive]);
                for(int i=0;i<150&&shell.Reader is not {Displayed:true};i++)await Task.Delay(40);
                int external=shell.CurrentRoute.Id;
                if(!LocalBooks.Independent(external)||shell.Reader is not {Displayed:true}||library.Find(external)?.File!=archive)return;
                code=61;
                var loopback=Mobile.LanInterface.Available().Single(n=>n.Address.Equals(IPAddress.Loopback));
                await shell.SwitchMobile(loopback,0);
                if(shell.Mobile is not {Running:true} server)return;
                using var client=new HttpClient(new HttpClientHandler{UseProxy=false}){BaseAddress=new Uri(server.Url),Timeout=TimeSpan.FromSeconds(10)};
                if(typeof(Mobile.MobileHost).Assembly.GetManifestResourceNames().Any(k=>k.StartsWith("NHShelf.Link.",StringComparison.Ordinal)))return;
                foreach(var asset in new[]{"","link.svg","mark-light.png","mark-dark.png","apple-touch-icon.png","main.css","main.js","app.webmanifest","sw.js"})
                    if((await client.GetByteArrayAsync(asset)).Length<100)return;
                code=62;
                client.DefaultRequestHeaders.Add("X-NHShelf","mobile");
                using var paired=await client.PostAsJsonAsync("api/pair",new {code=server.Pairing.Current.Scan});
                if(!paired.IsSuccessStatusCode)return;
                using var action=await client.PostAsJsonAsync("api/action",new {op="read",id=external,source="local"});
                if(!action.IsSuccessStatusCode||(await client.GetByteArrayAsync($"media/{external}/local/1")).Length<100)return;
                if(withTray)
                {
                    // Exercise the published single-file resource and WPF window
                    // against Explorer, without accessing the installed profile.
                    code=41;
                    using var glyph=typeof(NotificationIcon).Assembly.GetManifestResourceStream("NHShelf.Tray.ico");
                    if(glyph==null || glyph.Length==0 || !library.TrayController.Registered)return;
                    for(int cycle=0;cycle<2;cycle++)
                    {
                        code=42;
                        shell.WindowState=WindowState.Minimized;
                        for(int i=0;i<100&&!library.TrayController.Hidden;i++)await Task.Delay(30);
                        if(shell.IsVisible || !library.TrayController.Registered || !library.TrayController.Hidden)return;
                        code=63;
                        using var status=await client.PostAsJsonAsync("api/action",new {op="state"});
                        if(!status.IsSuccessStatusCode)return;
                        code=43;
                        library.BringBack();
                        if(!shell.IsVisible || shell.WindowState!=WindowState.Normal || library.TrayController.Hidden)return;
                    }
                    code=44;
                    library.SetCloseToTray(true);shell.Close();
                    for(int i=0;i<100&&!library.TrayController.Hidden;i++)await Task.Delay(30);
                    if(!library.TrayController.Hidden||shell.IsVisible)return;
                    library.BringBack();
                    if(!shell.IsVisible||shell.Reader==null)return;
                }
                code=64;
                await shell.SwitchMobile(null);
                if(server.Running||shell.Mobile!=null)return;
                code = 8; library.ExitProgram(); shell = null;
                var restarted = new ReviewSource();
                using var verify = new Bookshelf.Shelf(root, restarted, true);
                if (verify.Books.Appearance!=Design.Sea) return;
                if (verify.Find(external)?.File!=archive||withTray && (library.TrayController.Registered || !verify.Books.Tray||!verify.CloseToTray))return;
                if (verify.Find(820001)?.Page!=3 || !verify.InQueue(820003) || !verify.HasFavorite(offered) ||
                    !restarted.Favorites.Contains(offered) || !verify.Books.Explore.FavoriteLikes.ContainsKey(offered) ||
                    !verify.Books.Tracking.Artists.ContainsKey(6)||!verify.Books.Tracking.Reports.ContainsKey(820003)||
                    File.Exists(Path.Combine(root, "favorites-key.dpapi"))) return;
                code = 0;
            }
            catch (Exception) { code += 10; }
            finally
            {
                shell?.Desk.ExitProgram();
                await Task.Delay(200);
                try { Directory.Delete(root, true); } catch (IOException) { if (code == 0) code = 9; }
                app.Shutdown(code);
            }
        };
        return app.Run();
    }
}
