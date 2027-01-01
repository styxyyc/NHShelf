using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
namespace Shelf;
public sealed partial class Main
{
    static bool DownloadProbe=>Environment.GetCommandLineArgs().Contains("--download-check");
    async Task CheckDownloadControls(){
        Directory.CreateDirectory(output);
        string report=Path.Combine(output,"download-check.txt");
        async Task Press(Button b){
            if(!b.IsEnabled||b.ActualWidth<=0)throw new Exception("Unavailable "+b.Content);
            ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
            await Task.Delay(250);
        }
        try{
            if(Environment.GetCommandLineArgs().Contains("--prefs-download")){
                await CheckDownloadPreferences();
                return;
            }
            page="下载";ShowList();
            foreach(int width in new[]{390,740}){
                Tools.Width=DownloadPane.Width=width;
                await Task.Delay(250);
                if(JobFilter.ColumnDefinitions.Count!=(width==390?3:6) || Grid.GetRow(QueueActions)!=(width==390?1:0)
                    || QueueActions.ActualWidth>width || QueueActions.ActualWidth==0)throw new Exception("layout "+width);
            }
            Tools.Width=DownloadPane.Width=double.NaN;
            if(StartDownloads.IsEnabled||PauseDownloads.IsEnabled)throw new Exception("empty");
            manager.Submit(Enumerable.Range(1,4).Select(i=>new DownloadRequest(i,"Sample "+i,"",3,false)).ToArray());
            RefreshJobs();
            await Task.Delay(400);
            await Press(StartDownloads);
            if(manager.Jobs.Count(j=>j.State==Phase.Running)!=2||JobList.SelectedItems.Count!=0)throw new Exception("start");
            JobList.SelectedItems.Add(JobList.Items[0]);
            JobList.SelectedItems.Add(JobList.Items[1]);
            if(SelectedJobs().Length!=2)throw new Exception("extended selection");
            if(!Equals(((ContentControl)JobFilter.Children[2]).Content,"等待中 2"))throw new Exception("counts");
            SelectJobFilter(2);
            await Press(PauseDownloads);
            if(manager.Jobs.Any(j=>j.State!=Phase.Paused)||PauseDownloads.IsEnabled)throw new Exception("pause");
            await Press(StartDownloads);
            if(manager.Jobs.Any(j=>j.State==Phase.Paused))throw new Exception("resume");
            File.WriteAllText(report,"PASS widths 390/740, counts, empty, start without selection, multi-select, filtered pause and resume all");
        }catch(Exception e){Environment.ExitCode=1;File.WriteAllText(report,e.ToString());}
        finally{manager.Dispose();Application.Current.Exit();}
    }
}
