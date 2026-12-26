using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Shapes;
using System.Windows.Markup;

namespace QingXi
{
    internal sealed class View
    {
        internal readonly Window Window;
        private readonly Engine engine;
        private readonly StackPanel rows;
        private readonly List<double> mem=new List<double>(),cpu=new List<double>();
        private readonly Dictionary<string,Line> lines=new Dictionary<string,Line>();
        private Frame last;
        private bool sortCpu;
        internal Button Pause, Run, Log, Help;
        internal bool Ready {get;private set;}
        internal static Brush Color(string hex)
        {
            var b=(SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }
        private static readonly Brush Green=Color("#087E70"),Gray=Color("#526B76"),Amber=Color("#A65207"),Blue=Color("#325BA1");
        private T Get<T>(string name) where T:class { return (T)Window.FindName(name); }
        private TextBlock Text(string n) { return Get<TextBlock>(n); }
        internal View(Engine control)
        {
            engine=control;
            var assembly=Assembly.GetExecutingAssembly();
            using(var file=assembly.GetManifestResourceStream("Main.xaml"))
                Window=(Window)XamlReader.Load(file);
            var mark=new BitmapImage();
            using(var stream=assembly.GetManifestResourceStream("Light.png"))
            {
                mark.BeginInit(); mark.CacheOption=BitmapCacheOption.OnLoad;
                mark.StreamSource=stream; mark.EndInit(); mark.Freeze();
            }
            Get<Image>("Brand").Source=mark;
            Window.Icon=mark;
            Window.MaxHeight=SystemParameters.WorkArea.Height;
            Window.Height=Math.Min(Window.Height,SystemParameters.WorkArea.Height-12);
            Window.Width=Math.Min(Window.Width,SystemParameters.WorkArea.Width-12);
            rows=Get<StackPanel>("Rows");
            Pause=Get<Button>("Pause"); Run=Get<Button>("Run"); Log=Get<Button>("Log"); Help=Get<Button>("Help");
            Get<Button>("SortCpu").Click+=delegate{ Sort(true); };
            Get<Button>("SortMem").Click+=delegate{ Sort(false); };
            Text("Cores").Text=Environment.ProcessorCount+" 个逻辑处理器";
            Get<Grid>("RAMChart").SizeChanged+=delegate{Plot();};
            Get<Grid>("CPUChart").SizeChanged+=delegate{Plot();};
            Get<ScrollViewer>("Scroll").ScrollChanged+=delegate {
                var scroll=Get<ScrollViewer>("Scroll");
                Get<Grid>("Columns").Margin=new Thickness(18,0,14+(scroll.ComputedVerticalScrollBarVisibility==Visibility.Visible?SystemParameters.VerticalScrollBarWidth:0),0);
            };
            DrawStatus();
        }
        private void Sort(bool byCpu)
        {
            sortCpu=byCpu;
            Get<Button>("SortCpu").Content=byCpu?"CPU ↓":"CPU";
            Get<Button>("SortMem").Content=byCpu?"内存":"内存 ↓";
            Get<Button>("SortCpu").Foreground=byCpu?Green:Gray;
            Get<Button>("SortMem").Foreground=byCpu?Gray:Green;
            Get<ScrollViewer>("Scroll").ScrollToTop();
            ShowRows(true);
        }
        internal void DrawStatus()
        {
            Text("Mode").Text=engine.Enabled?"自动调节中":"已暂停调节";
            Text("Hint").Text=!engine.Enabled?"仅显示实时数据，不执行新调节":engine.Pending?"部分调整正在尝试恢复":
                last!=null && last.Audio==null?"暂未读到音频会话，已暂停新操作，稍后自动重试":
                engine.Lowered>0||engine.TrimCount>0?"正在为 "+engine.Lowered+" 个应用降低 CPU 负载    ·    累计整理工作集 "+engine.TrimCount+" 次":
                "内存持续达到 85% 时自动整理，CPU 繁忙时自动降载";
            Pause.Content=engine.Enabled?"暂停调节":"继续调节";
            Get<Ellipse>("Dot").Fill=engine.Enabled?Green:Amber;
            Text("Note").Text=engine.Summary; Text("Note").ToolTip=engine.Summary;
            Run.IsEnabled=engine.Enabled && Ready;
            ShowRows(false);
        }
        private void ShowRows(bool force)
        {
            if(last==null) return;
            var groups=last.Groups.OrderByDescending(g=>sortCpu?g.Cpu:g.Bytes).ThenBy(g=>g.Name).ToList();
            foreach(var key in lines.Keys.Where(k=>!groups.Any(g=>g.Path==k)).ToList())
            { rows.Children.Remove(lines[key].Root); lines.Remove(key); }
            int i=0;
            bool stable=rows.IsMouseOver || rows.IsKeyboardFocusWithin;
            foreach(var g in groups)
            {
                Line line;
                if(!lines.TryGetValue(g.Path,out line))
                {
                    line=new Line(g,delegate(Group item){engine.ToggleExclude(item); DrawStatus();});
                    rows.Children.Add(line.Root); lines.Add(g.Path,line);
                }
                if((force || !stable) && rows.Children.IndexOf(line.Root)!=i)
                {rows.Children.Remove(line.Root);rows.Children.Insert(i,line.Root);}
                line.Render(g,engine);
                i++;
            }
            Text("Tally").Text=groups.Count+" 个应用";
            Text("Empty").Visibility=groups.Count==0?Visibility.Visible:Visibility.Collapsed;
            Text("Empty").Text="当前没有可管理的桌面应用";
        }
        internal void Update(Frame fresh)
        {
            Ready=last!=null;
            last=fresh;
            var s=fresh.Sample;
            Text("Refresh").Text="每 2 秒更新";
            Text("At").Text=DateTime.Now.ToString("HH:mm:ss");
            UpdateStat("Mem",s.MemoryPercent,85);
            UpdateStat("Cpu",s.CpuPercent,75);
            Text("Free").Text=s.AvailableBytes>=0?"可用 "+Engine.Size(s.AvailableBytes)+" / "+(s.TotalBytes/1073741824.0).ToString("0.0")+" GB":"暂无内存数据";
            Add(mem,s.MemoryPercent); Add(cpu,s.CpuPercent);
            DrawStatus(); Plot();
        }
        private void UpdateStat(string name,double percent,int threshold)
        {
            Text(name).Text=percent<0?"—":percent.ToString("0")+"%";
            Text(name+"State").Text=percent<0?"采样中":percent>=threshold?"偏高":"正常";
            Text(name+"State").Foreground=percent>=threshold?Amber:Green;
        }
        private void Add(List<double> points,double value)
        {
            if(value<0) return;
            if(points.Count>=30) points.RemoveAt(0);
            points.Add(value);
        }
        private void Plot()
        {
            Graph(mem,"RAMChart","R");
            Graph(cpu,"CPUChart","C");
        }
        private void Graph(List<double> series,string container,string prefix)
        {
            Grid chart=Get<Grid>(container);
            double width=chart.ActualWidth-4, height=chart.ActualHeight-4;
            if(series.Count==0 || width<1 || height<1) return;
            var points=series.Select((n,i)=>new Point(2+width*(30+i-series.Count)/29,2+height*(1-n/100))).ToArray();
            if(points.Length==1) points=new[]{new Point(points[0].X-2,points[0].Y),points[0]};
            foreach(bool fill in new[]{false,true})
            {
                var geo=new StreamGeometry();
                using(var c=geo.Open())
                {
                    c.BeginFigure(points[0],fill,fill);
                    for(int i=1;i<points.Length;i++) c.LineTo(points[i],true,true);
                    if(fill) {
                        c.LineTo(new Point(points.Last().X,height+2),false,false);
                        c.LineTo(new Point(points.First().X,height+2),false,false);
                    }
                }
                geo.Freeze();
                Get<Path>(prefix+(fill?"Area":"Line")).Data=geo;
            }
        }
        private sealed class Line
        {
            [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
            private static extern uint ExtractIconExW(string path,int index,out IntPtr large,out IntPtr small,uint count);
            [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
            private static ImageSource Icon(string path)
            {
                IntPtr a=IntPtr.Zero,b=IntPtr.Zero;
                try
                {
                    if(ExtractIconExW(path,0,out a,out b,1)>0 && a!=IntPtr.Zero)
                    {
                        var image=Imaging.CreateBitmapSourceFromHIcon(a,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                        image.Freeze(); return image;
                    }
                }
                catch(ArgumentException) {} catch(ExternalException) {}
                finally { if(a!=IntPtr.Zero)DestroyIcon(a); if(b!=IntPtr.Zero && a!=b)DestroyIcon(b); }
                return null;
            }
            internal readonly Grid Root=new Grid {Height=44,Margin=new Thickness(18,0,14,0)};
            private readonly TextBlock name,ram,cp,state;
            private readonly Button action;
            private Group current;
            private TextBlock Label(int column,bool numeric)
            {
                TextBlock t=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,
                    HorizontalAlignment=numeric?HorizontalAlignment.Right:HorizontalAlignment.Center,
                    Margin=numeric?new Thickness(2,0,15,0):new Thickness(0),FontSize=numeric?14:13};
                if(numeric) t.FontFamily=new FontFamily("Segoe UI Semibold");
                Grid.SetColumn(t,column); Root.Children.Add(t); return t;
            }
            internal Line(Group g,Action<Group> click)
            {
                foreach(int n in new[]{0,105,90,133,76})
                    Root.ColumnDefinitions.Add(new ColumnDefinition {Width=n==0?new GridLength(1,GridUnitType.Star):new GridLength(n)});
                var line=new Border {VerticalAlignment=VerticalAlignment.Bottom,Height=1,Background=Color("#EFF2F4")};
                Grid.SetColumnSpan(line,5);Root.Children.Add(line);
                Image logo=new Image {Width=23,Height=23,Source=Icon(g.Path),HorizontalAlignment=HorizontalAlignment.Left};
                Root.Children.Add(logo);
                name=Label(0,false); name.Margin=new Thickness(33,0,5,0);name.HorizontalAlignment=HorizontalAlignment.Stretch;
                name.FontSize=14;name.ToolTip=g.Path;
                ram=Label(1,true);cp=Label(2,true);state=Label(3,false);
                action=new Button {Padding=new Thickness(8,0,8,0),Height=28,MinWidth=58,HorizontalAlignment=HorizontalAlignment.Center};
                action.Click+=delegate{click(current);};Grid.SetColumn(action,4);Root.Children.Add(action);
            }
            internal void Render(Group g,Engine engine)
            {
                current=g;
                string title=g.Name;
                switch(title.ToLowerInvariant()) {
                    case "chrome":title="Google Chrome";break;
                    case "msedge":title="Microsoft Edge";break;
                    case "weixin":case "wechat":title="微信";break;
                }
                name.Text=title+(g.Members.Count>1?"  ("+g.Members.Count+")":"");
                ram.Text=Engine.Size(g.Bytes);cp.Text=g.Cpu<0?"—":g.Cpu.ToString("0.0")+"%";
                state.Text=engine.Status(g);
                state.Foreground=state.Text.Contains("保护")?Blue:state.Text.Contains("降载")||state.Text.Contains("节流")||state.Text.Contains("整理")?Green:Gray;
                bool off=engine.Excluded.Contains(g.Path);
                action.Content=off?"加入":"排除";
                action.ToolTip=off?"重新参与自动调节":"本次运行不再处理此应用，并撤销已有 CPU 调整";
            }
        }
    }
}
