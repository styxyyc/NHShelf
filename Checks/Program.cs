using NativeShelf.Core;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Text;

namespace NativeChecks;

sealed class Memory : ICache
{
    readonly Dictionary<(string, string), CacheItem> data = [];
    public CacheItem? Load(string scope, string path) => data.GetValueOrDefault((scope, path));
    public void Save(string scope, string path, byte[] bytes) => data[(scope, path)] = new(DateTimeOffset.UtcNow, bytes);
    public void Invalidate(string scope, string prefix)
    {
        foreach (var k in data.Keys.Where(k => k.Item1 == scope && k.Item2.StartsWith(prefix)).ToArray()) data.Remove(k);
    }
}

internal static partial class Program
{
    static int passed;
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("FAIL " + label);
        Console.WriteLine("PASS " + label);
        passed++;
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("NHSHELF_TEST_DESKTOP") is {Length:>0} expected)
        {
            var name = new StringBuilder(256);
            if (!expected.StartsWith("NHShelfTest_",StringComparison.Ordinal) ||
                !GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()),2,name,512,out _) ||
                name.ToString()!=expected)
            {
                Console.Error.WriteLine("Refusing to open a test window on an unexpected desktop.");
                return 78;
            }
        }
        if(args is ["--open-peer",var channel,var file] && Guid.TryParseExact(channel,"N",out _)) return FilePeer(channel,file);
        if(args is ["--tray-peer",var token] && Guid.TryParseExact(token,"N",out _)) return TrayPeer(token);
        if(args is ["--compat-worker",var fixture,var step])return CompatibilityWorker(fixture,step);
        if (args is not ([] or ["--discovery" or "--shelf-restart" or "--interop-peer" or "--rust-lan" or "--rust-import" or "--rust-reader" or "--rust-shelf" or "--rust-core" or "--pixels" or "--pixel-fallback" or "--covers" or "--visuals" or "--mobile" or "--mobile-browser" or "--mobile-lan" or "--naming" or "--naming-bench" or "--bench"
            or "--themes" or "--theme-layout" or "--local-open" or "--collection" or "--browse" or "--tray" or "--tray-shell" or "--transfer" or "--network" or "--layout" or "--interaction" or "--experience" or "--series" or "--series-study" or "--tracking-ui" or "--hover" or "--drift" or "--challenge" or "--recommend" or "--naming-ui" or "--sources" or "--scale" or "--integrated" or "--compat"]
            or ["--series-study" or "--drift" or "--challenge" or "--recommend", "--report-only"]))
        {
            Console.Error.WriteLine("Unknown or combined test options. Choose a single suite.");
            return 64;
        }
        Console.WriteLine("SUITE " + (args.Length==0?"native":args[0][2..]));
        if(args is ["--pixels" or "--pixel-fallback"])
        {
            try { PixelChecks(args[0]=="--pixels"); Console.WriteLine($"OK {passed} reader pixel checks"); return 0; }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        if (args.Contains("--series-study")) return SeriesStudy(args.Contains("--report-only"))?0:1;
        if (args.Contains("--naming")) { NamingChecks(); Console.WriteLine($"OK {passed} naming checks"); return 0; }
        if (args.Contains("--naming-bench")) { NamingPerformance(); return 0; }
        if (args.Contains("--drift")) return DriftStudy(args.Contains("--report-only"));
        if (args.Contains("--challenge")) return Challenge(args.Contains("--report-only"));
        if (args.Contains("--recommend")) return Recommend(args.Contains("--report-only"));
        if (args.Contains("--bench")) { Benchmarks(); return 0; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 1;
        app.Startup += async (_, _) =>
        {
            try
            {
                if(args is ["--discovery"]) await DiscoveryChecks();
                else if(args is ["--shelf-restart"]) await ShelfRestartChecks();
                else if(args is ["--interop-peer"]) await RustLanChecks(true);
                else if(args is ["--rust-lan"]) await RustLanChecks();
                else if(args is ["--rust-import"]) RustImportChecks();
                else if(args is ["--rust-reader"]) RustReaderChecks();
                else if(args is ["--rust-shelf"]) RustShelfChecks();
                else if(args is ["--rust-core"]) await RustChecks();
                else if(args is ["--mobile" or "--mobile-browser" or "--mobile-lan"])await MobileChecks(args[0]);
                else if(args.Contains("--themes")) await ThemeChecks();
                else if(args.Contains("--visuals")) await Visuals();
                else if(args.Contains("--covers")) await CoverChecks();
                else if(args.Contains("--theme-layout"))
                {
                    for (int i=0; i<NativeShelf.UI.Design.Styles.Length; i++)
                    foreach (bool dark in new[]{false,true})
                    {
                        Console.WriteLine($"LAYOUT {i} {NativeShelf.UI.Design.Styles[i].Name} dark={dark}");
                        await ControlLayout(i,dark);
                    }
                }
                else if(args.Contains("--local-open")) await LocalOpenChecks();
                else if(args.Contains("--collection")) await UnifiedFavorites();
                else if(args.Contains("--browse")) await BrowseTests();
                else if (args.Contains("--tray")) await TrayChecks();
                else if (args.Contains("--tray-shell")) await TrayShellChecks();
                else if (args.Contains("--transfer")) await TransferChecks();
                else if (args.Contains("--network")) await NetworkScenarios();
                else if (args.Contains("--layout")) await ControlLayout();
                else if (args.Contains("--interaction")) await Interactions();
                else if (args.Contains("--experience")) await Experience();
                else if (args.Contains("--series")) await SeriesChecks();
                else if (args.Contains("--tracking-ui")) await TrackingWindow();
                else if (args.Contains("--hover")) await HoverChecks();
                else if (args.Contains("--naming-ui")) await NamingWindow();
                else if (args.Contains("--sources")) await CandidateChecks();
                else if (args.Contains("--scale")) await ScaleChecks();
                else if (args.Contains("--integrated")) await Integrated();
                else if (args.Contains("--compat")) await Compatibility();
                else await Offline();
                Console.WriteLine($"OK {passed} checks");
                code = 0;
            }
            catch (Exception e) { Console.WriteLine(e); }
            finally { app.Shutdown(code); }
        };
        app.Run();
        return code;
    }
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32")] static extern IntPtr GetThreadDesktop(uint id);
    [DllImport("user32",CharSet=CharSet.Unicode)]
    static extern bool GetUserObjectInformation(IntPtr obj,int index,StringBuilder name,int size,out int needed);
    static string Fresh() => Directory.CreateTempSubdirectory("NHNativeTests-").FullName;
    static async Task Offline()
    {
        NamingChecks();
        await ProtocolChecks();
        await FileChecks();
        await LocalChecks();
        await Windows();
        await AccountWindow();
        await ReaderTraffic();
    }
}
