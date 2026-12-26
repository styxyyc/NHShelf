using NativeShelf.Core;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Text.Json;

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
        if(args is ["--open-peer",var channel,var file] && Guid.TryParseExact(channel,"N",out _)) return FilePeer(channel,file);
        if(args is ["--tray-peer",var token] && Guid.TryParseExact(token,"N",out _)) return TrayPeer(token);
        if(args is ["--compat-worker",var fixture,var step])return CompatibilityWorker(fixture,step);
        if (args is not ([] or ["--mobile" or "--mobile-browser" or "--mobile-lan" or "--naming" or "--naming-bench" or "--bench"
            or "--local-open" or "--collection" or "--browse" or "--tray" or "--tray-shell" or "--transfer" or "--network" or "--layout" or "--interaction" or "--experience" or "--series" or "--series-study" or "--tracking-ui" or "--hover" or "--drift" or "--challenge" or "--recommend" or "--naming-ui" or "--sources" or "--scale" or "--integrated" or "--compat"]
            or ["--series-study" or "--drift" or "--challenge" or "--recommend", "--report-only"]))
        {
            Console.Error.WriteLine("Unknown or combined test options. Choose a single suite.");
            return 64;
        }
        Console.WriteLine("SUITE " + (args.Length==0?"native":args[0][2..]));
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
                if(args is ["--mobile" or "--mobile-browser" or "--mobile-lan"])await MobileChecks(args[0]);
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
