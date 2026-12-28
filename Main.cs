using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

[assembly:AssemblyTitle("轻息 2.1")]
[assembly:AssemblyProduct("轻息 · 自动调节")]
[assembly:AssemblyVersion("2.1.0.0")]
[assembly:AssemblyFileVersion("2.1.0.0")]
namespace QingXi
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            bool first;
            using(var activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\QingXi2.7A6053D9",out first))
            {
                if(!first) { activate.Set(); return 0; }
                System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
                var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
                string warning;
                var preferences=Preferences.Load(out warning);
                using(var engine=new Engine(preferences))
                {
                    try
                    {
                        if(args.Contains("--monitor") || warning!=null) engine.Pause(true);
                        if(warning!=null) engine.Log(warning);
                        using(var ui=new Desktop(engine,activate,warning))
                        {
                            app.MainWindow=ui.view.Window;
                            return app.Run(app.MainWindow);
                        }
                    }
                    catch(Exception e)
                    {
                        engine.Pause(true);
                        MessageBox.Show("轻息已停止调节。\n"+e.GetBaseException().Message,"轻息 2.1",MessageBoxButton.OK,MessageBoxImage.Warning);
                        return 1;
                    }
                }
            }
        }
    }

    internal sealed class Desktop : IDisposable
    {
        internal readonly View view;
        private readonly Engine engine;
        private readonly Observer observer=new Observer();
        private readonly EventWaitHandle activate;
        private readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(2)};
        private readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        private readonly Forms.ContextMenuStrip menu=new Forms.ContextMenuStrip();
        private readonly Forms.ToolStripMenuItem pauseItem=new Forms.ToolStripMenuItem();
        private readonly System.Drawing.Icon icon;
        private ForegroundEvents hook;
        private List<Group> groups=new List<Group>();
        private bool closing,sampling,requested;
        private double lastTrayTrim=-600, lastPoll=-600, resumeAt;
        private bool idle, invalidSettings;
        private readonly Forms.ToolStripMenuItem timedPause=new Forms.ToolStripMenuItem("暂停 15 分钟");
        internal Desktop(Engine engine,EventWaitHandle activate,string warning)
        {
            this.engine=engine; this.activate=activate;
            if(engine.Enabled) engine.Focus(Native.Foreground(),groups);
            view=new View(engine);
            invalidSettings=warning!=null;
            engine.PreferencesChanged+=SavePreferences;
            view.Settings.Click+=delegate{
                var options=SettingsDialog.Edit(view.Window,engine.Options);
                if(options==null) return;
                invalidSettings=false;
                requested=false;
                engine.Configure(options);
                view.DrawStatus();
            };
            icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            tray.Icon=icon; tray.Text="轻息 2.1 · 双击打开";
            menu.Items.Add("打开轻息",null,delegate{Show();});
            menu.Items.Add(pauseItem);
            pauseItem.Click+=delegate{Toggle();};
            menu.Items.Add(timedPause);
            timedPause.Enabled=engine.Enabled;
            timedPause.Click+=delegate{ if(engine.Enabled) Toggle(true); };
            pauseItem.Text=engine.Enabled?"暂停调节":"继续调节";
            menu.Items.Add("退出并恢复 CPU",null,delegate{view.Window.Close();});
            tray.ContextMenuStrip=menu;
            tray.DoubleClick+=delegate{Show();};
            view.Window.Loaded+=delegate{
                if(hook!=null) return;
                hook=new ForegroundEvents(Focus);
                Focus(Native.Foreground());
                if(!hook.Registered) engine.Log("前台通知不可用，改为每 2 秒核对前台应用。");
                if(warning!=null) MessageBox.Show(view.Window,warning+"\n已暂停调节。请打开「调节设置」核对后保存。","轻息 2.1",MessageBoxButton.OK,MessageBoxImage.Warning);
                timer.Start();
                Poll();
            };
            view.Window.StateChanged+=delegate{
                if(!closing && view.Window.WindowState==WindowState.Minimized)
                {
                    tray.Visible=true; view.Window.Hide();
                    // Once the UI is hidden the engine no longer needs most of its drawing pages.
                    if(engine.Enabled && Engine.Now-lastTrayTrim>=300)
                    {
                        lastTrayTrim=Engine.Now;
                        view.Window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
                            if(closing || view.Window.IsVisible) return;
                            using(var self=System.Diagnostics.Process.GetCurrentProcess())
                            using(Handle h=Native.OpenProcess(Native.Query|Native.Quota,false,self.Id))
                                if(!h.IsInvalid) Native.K32EmptyWorkingSet(h);
                        }));
                    }
                }
            };
            view.Window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e)
            {
                closing=true;timer.Stop();
                engine.Pause(true);
                if(engine.Pending && MessageBox.Show("还有 CPU 设置尚未成功恢复。退出后可重新打开对应应用来恢复。仍要退出吗？","轻息 2.1",
                    MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.No)
                { e.Cancel=true; closing=false; timer.Start(); Show(); view.DrawStatus(); }
            };
            timer.Tick+=delegate{
                if(activate.WaitOne(0)) Show();
                if(resumeAt>0 && Engine.Now>=resumeAt && !engine.Enabled) Toggle();
                if(!view.Window.IsVisible && !engine.Pending)
                {
                    if(!engine.Enabled) return;
                    if(hook.Registered && idle && engine.Lowered==0 && Engine.Now-lastPoll<3.8) return;
                }
                Poll();
            };
            view.Pause.Click+=delegate{Toggle();};
            view.Run.Click+=delegate{
                requested=true;view.Run.Content="正在分析…";view.Run.IsEnabled=false;
                Poll();
            };
            view.Log.Click+=delegate{
                Info("本次调节记录",engine.History.Count==0?"尚未执行调节。触发内存整理、CPU 降载或恢复后，这里会显示时间和结果。":String.Join("\n\n",engine.History));
            };
            view.Help.Click+=delegate{
                string license;
                using(var read=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("EnergyStar-LICENSE.txt")))
                    license=read.ReadToEnd();
                using(var read=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE")))
                    license+="\n\n"+read.ReadToEnd();
                Info("轻息 2.1  ·  使用说明",
@"启动后自动观察约 12 秒。其他应用可以保持打开，无需最小化或勾选。最小化轻息会收进托盘，右键可暂停 15 分钟。正常关闭轻息会尝试恢复 CPU 设置。

调节设置
可以分别关闭内存整理、CPU 降载或 CPU Sets。设置与排除名单按应用完整路径保存在本机。退出后仍然生效。点击应用右侧的「排除」会立即撤销对它的 CPU 调整。

立即减压
在已开启的功能范围内，按占用选择最多 10 个低活动进程整理内存。仅对占用整机 CPU 达 1% 的后台应用尝试降载 2 分钟。达到 15% 时还可启用 CPU Sets 约 30 秒。切回前台会提前恢复。

自动整理内存
内存连续 3 次达到阈值（默认 85%）时，每批最多整理 3 个低活动进程，批次间隔 30 秒。同一进程至少间隔 5 分钟。约 30 秒后工作集回到原来的 80% 或更高，冷却延长到 30 分钟。工作集含共享页，数值变化不能视为释放量。再次访问可能短暂卡顿。

自动 CPU 降载
后台应用持续繁忙时降低普通优先级并尝试节能调度。整机持续达到 75% 且该应用达到 15% 时，尝试让它优先使用约四分之一的逻辑处理器。后台任务可能变慢。暂停可恢复设置。

保护范围
前台、刚离开前台约 12 秒的应用、活跃音频、大量读写、系统关键进程及权限不足的进程会被跳过。列表仅含可识别的窗口应用及部分托盘应用，括号为进程数。重要下载或转码任务请手动排除。轻息不安装服务、不设置自启、不联网更新。

开源说明
前台事件订阅改编自 imbushuo/EnergyStar。内存阈值、冷却和排除策略参考 henrypp/memreduct 和 IgorMundstein/WinMemoryCleaner，独立实现。

"+license);
            };
        }
        private void SavePreferences()
        {
            string warning="原设置未能读取，请在「调节设置」中核对并保存。";
            if(!invalidSettings && engine.Options.Save(out warning)) return;
            engine.Log(warning+" 变更仅在本次运行有效。");
            MessageBox.Show(view.Window,engine.Summary,"轻息 2.1",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        private void Toggle(bool timed=false)
        {
            requested=false;
            engine.Pause(engine.Enabled);
            resumeAt=timed?Engine.Now+900:0;
            if(timed) engine.Log("已暂停 15 分钟，将于 "+DateTime.Now.AddMinutes(15).ToString("HH:mm")+" 自动继续。");
            view.Run.Content="立即减压";
            RefreshTray();
            view.DrawStatus();
            if(engine.Enabled) Poll();
        }
        private void RefreshTray()
        {
            timedPause.Enabled=engine.Enabled;
            pauseItem.Text=engine.Enabled?"暂停调节":"继续调节";
            tray.Text=engine.Enabled?"轻息 2.1 · 自动调节中  |  "+engine.Lowered+" 个应用降载":
                resumeAt>0?"轻息 2.1 · 已定时暂停":"轻息 2.1 · 已暂停";
        }
        private void Focus(int id)
        {
            if(closing || !engine.Enabled) return;
            try {engine.Focus(id,groups);}
            catch(Exception) {engine.Pause(true); resumeAt=0; RefreshTray();}
        }
        private async void Poll()
        {
            if(closing || sampling) return;
            sampling=true; lastPoll=Engine.Now;
            try
            {
                Frame fresh=await Task.Run(()=>observer.Read());
                if(closing) return;
                groups=fresh.Groups;
                bool manual=requested;
                requested=false;
                engine.Step(fresh,manual,Engine.Now);
                view.Run.Content="立即减压";
                if(view.Window.IsVisible) view.Update(fresh);
                idle=fresh.Sample.MemoryPercent<engine.Options.Threshold-3 && fresh.Sample.CpuPercent>=0 &&
                    fresh.Sample.CpuPercent<45 && !fresh.Groups.Any(g=>g.Cpu>=5);
                RefreshTray();
            }
            catch(Exception ex)
            {
                if(closing) return;
                engine.Pause(true); requested=false; resumeAt=0;
                engine.Log("采样或调节异常，已暂停。"+ex.GetBaseException().Message);
                RefreshTray();
                view.Run.Content="立即减压";
                view.DrawStatus();
            }
            finally {sampling=false;}
        }
        private void Show()
        {
            if(closing) return;
            view.Window.Show(); view.Window.WindowState=WindowState.Normal;
            view.Window.Activate(); tray.Visible=false; Poll();
        }
        private void Info(string title,string content)
        {
            var body=new TextBox {Text=content, IsReadOnly=true, TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(20),FontSize=14,
                Foreground=View.Color("#233F45"),Background=View.Color("#F8FBFC"),BorderThickness=new Thickness(0)};
            TextBlock.SetLineHeight(body,23);
            var info=new Window { Owner=view.Window, Title=title,Icon=view.Window.Icon, Width=610,
                Height=Math.Min(SystemParameters.WorkArea.Height-35,480),MinWidth=410,MinHeight=250,
                WindowStartupLocation=WindowStartupLocation.CenterOwner, Content=body,FontFamily=view.Window.FontFamily };
            info.ShowDialog();
        }
        public void Dispose()
        {
            closing=true; timer.Stop();
            engine.PreferencesChanged-=SavePreferences;
            if(hook!=null) hook.Dispose();
            tray.Visible=false; tray.Dispose(); menu.Dispose();icon.Dispose();
        }
    }
}
