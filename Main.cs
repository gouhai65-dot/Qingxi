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

[assembly:AssemblyTitle("轻息 2")]
[assembly:AssemblyProduct("轻息 · 自动调节")]
[assembly:AssemblyVersion("2.0.0.0")]
[assembly:AssemblyFileVersion("2.0.0.0")]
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
                using(var engine=new Engine())
                {
                    try
                    {
                        if(args.Contains("--monitor")) engine.Pause(true);
                        using(var ui=new Desktop(engine,activate))
                        {
                            app.MainWindow=ui.view.Window;
                            return app.Run(app.MainWindow);
                        }
                    }
                    catch(Exception e)
                    {
                        engine.Pause(true);
                        MessageBox.Show("轻息已停止调节。\n"+e.GetBaseException().Message,"轻息 2",MessageBoxButton.OK,MessageBoxImage.Warning);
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
        private double lastTrayTrim=-600;
        internal Desktop(Engine engine,EventWaitHandle activate)
        {
            this.engine=engine; this.activate=activate;
            view=new View(engine);
            icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            tray.Icon=icon; tray.Text="轻息 2 · 双击打开";
            menu.Items.Add("打开轻息",null,delegate{Show();});
            menu.Items.Add(pauseItem);
            pauseItem.Click+=delegate{Toggle();};
            pauseItem.Text=engine.Enabled?"暂停调节":"继续调节";
            menu.Items.Add("退出并恢复 CPU",null,delegate{view.Window.Close();});
            tray.ContextMenuStrip=menu;
            tray.DoubleClick+=delegate{Show();};
            view.Window.Loaded+=delegate{
                if(hook!=null) return;
                hook=new ForegroundEvents(Focus);
                if(!hook.Registered) engine.Log("前台通知不可用，改为每 2 秒核对前台应用。");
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
                if(engine.Pending && MessageBox.Show("还有 CPU 设置尚未成功恢复。退出后可重新打开对应应用来恢复。仍要退出吗？","轻息 2",
                    MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.No)
                { e.Cancel=true; closing=false; timer.Start(); Show(); view.DrawStatus(); }
            };
            timer.Tick+=delegate{
                if(activate.WaitOne(0)) Show();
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
                Info("轻息 2  ·  使用说明",
@"打开即自动监测。其他应用只要不在前台即可参与，无需关闭、最小化或勾选。最小化轻息会收进系统托盘，双击托盘图标可打开。关闭轻息会退出并恢复调度设置。

立即减压
主动分析后台应用，按占用挑选最多 10 个低活动进程整理内存，同时短时降低符合条件的后台应用优先级。切回应用会撤销 CPU 调整。排除会停止本次运行中对该应用的调节。

自动整理内存
连续 3 次采样内存达到 85% 时，每批最多整理 3 个大的低活动进程。后台观察期为 12 秒，自动批次间隔 30 秒，同一进程至少间隔 5 分钟。工作集含共享页，不能视为释放量。再次访问可能短暂卡顿或重新占用内存。

自动 CPU 降载
后台应用持续占用较高时，降低普通优先级并尝试节能调度。整机持续达 75% 且该应用达到 15% 时，还会尝试让它优先使用约四分之一的逻辑处理器。立即减压时也可对达到 15% 的后台应用触发此策略。后台任务可能变慢。暂停可恢复设置。

保护范围
跳过前台、检测到活跃音频、大量读写、系统关键进程及权限不足的进程。列表包含当前用户可识别的窗口应用和部分托盘应用。括号为进程数。无法识别所有后台业务，下载、转码等重要任务可点排除。没有常驻服务、开机启动或联网更新。

开源说明
前台事件订阅改编自 imbushuo/EnergyStar。内存阈值、冷却和排除策略参考 henrypp/memreduct 和 IgorMundstein/WinMemoryCleaner，独立实现。

"+license);
            };
        }
        private void Toggle()
        {
            requested=false;
            engine.Pause(engine.Enabled);
            view.Run.Content="立即减压";
            pauseItem.Text=engine.Enabled?"暂停调节":"继续调节";
            view.DrawStatus();
        }
        private void Focus(int id)
        {
            if(closing || !engine.Enabled) return;
            try {engine.Focus(id,groups);}
            catch(Exception) {engine.Pause(true);}
        }
        private async void Poll()
        {
            if(closing || sampling) return;
            sampling=true;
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
                tray.Text=engine.Enabled?"轻息 2 · 自动调节中  |  "+engine.Lowered+" 个应用降载":"轻息 2 · 已暂停";
            }
            catch(Exception ex)
            {
                if(closing) return;
                engine.Pause(true); requested=false;
                engine.Log("采样或调节异常，已暂停。"+ex.GetBaseException().Message);
                pauseItem.Text="继续调节";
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
            if(hook!=null) hook.Dispose();
            tray.Visible=false; tray.Dispose(); menu.Dispose();icon.Dispose();
        }
    }
}
