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
        private readonly List<Point> mem=new List<Point>(),cpu=new List<Point>();
        private double at;
        private string query="";
        private readonly Dictionary<string,Line> lines=new Dictionary<string,Line>();
        private Frame last;
        private bool sortCpu;
        internal Button Pause, Run, Log, Help, Settings;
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
            Settings=Get<Button>("Settings");
            var filter=Get<TextBox>("Filter");
            filter.TextChanged+=delegate {
                query=filter.Text.Trim();
                bool empty=filter.Text.Length==0;
                Text("Placeholder").Visibility=empty?Visibility.Visible:Visibility.Collapsed;
                Get<Button>("ClearFilter").Visibility=empty?Visibility.Collapsed:Visibility.Visible;
                Get<ScrollViewer>("Scroll").ScrollToTop();
                ShowRows(true);
            };
            filter.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
                if(e.Key==System.Windows.Input.Key.Escape) filter.Clear();
            };
            Get<Button>("ClearFilter").Click+=delegate{filter.Clear();filter.Focus();};
            Get<Button>("SortCpu").Click+=delegate{ Sort(true); };
            Get<Button>("SortMem").Click+=delegate{ Sort(false); };
            Text("Cores").Text=Environment.ProcessorCount+" 个逻辑处理器";
            Get<Grid>("RAMChart").SizeChanged+=delegate{Plot();};
            Get<Grid>("CPUChart").SizeChanged+=delegate{Plot();};
            var scroll=Get<ScrollViewer>("Scroll");
            Action align=delegate {
                double bar=Math.Max(0,scroll.ActualWidth-rows.ActualWidth);
                Get<Grid>("Columns").Margin=new Thickness(18,0,14+Math.Min(40,bar),0);
            };
            rows.SizeChanged+=delegate{align();};
            scroll.SizeChanged+=delegate{align();};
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
            var opt=engine.Options;
            int active=engine.Lowered;
            Text("Mode").Text=!engine.Enabled?"已暂停调节":!opt.Memory?"仅调节 CPU":!opt.Cpu?"仅调节内存":"自动调节中";
            string policy=opt.Memory?"内存持续达到 "+opt.Threshold+"% 时整理":"";
            if(opt.Cpu) policy+=(opt.Memory?"，":"")+"后台 CPU 持续繁忙时降载";
            Text("Hint").Text=engine.Pending?"部分 CPU 调整正在尝试恢复":
                !engine.Enabled?"仅显示实时数据，不执行新调节":
                last!=null && last.Audio==null?"暂未读到音频会话，已暂停新操作，稍后自动重试":
                active>0 || engine.TrimCount>0 ? (active>0?"正在为 "+active+" 个应用降低 CPU 负载":"当前没有应用降载")+
                    (engine.TrimCount>0?"    ·    本次已整理工作集 "+engine.TrimCount+" 次":"") : policy;
            Text("Hint").ToolTip=policy;
            if(last!=null) UpdateStat("Mem",last.Sample.MemoryPercent,opt.Threshold);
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
            int i=0, shown=0;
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
                if(line.Render(g,engine,query)) shown++;
                i++;
            }
            Text("Tally").Text=(query.Length>0?shown+" / ":"")+groups.Count+" 个应用";
            Text("Empty").Visibility=shown==0?Visibility.Visible:Visibility.Collapsed;
            Text("Empty").Text=query.Length>0?"没有匹配项，按 Esc 清空搜索":"当前没有可管理的桌面应用";
        }
        internal void Update(Frame fresh) { Update(fresh,Engine.Now); }
        internal void Update(Frame fresh,double time)
        {
            at=time;
            Ready=last!=null;
            last=fresh;
            var s=fresh.Sample;
            Text("Refresh").Text="每 2 秒更新";
            Text("At").Text=DateTime.Now.ToString("HH:mm:ss");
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
        private void Add(List<Point> points,double value)
        {
            points.RemoveAll(p=>at-p.X>60);
            if(value<0 || (points.Count>0 && at-points.Last().X>6)) points.Clear();
            if(value<0) return;
            if(points.Count>0 && at-points.Last().X<0.25) points.RemoveAt(points.Count-1);
            points.Add(new Point(at,value));
        }
        private void Plot()
        {
            Graph(mem,"RAMChart","R");
            Graph(cpu,"CPUChart","C");
        }
        private void Graph(List<Point> series,string container,string prefix)
        {
            Grid chart=Get<Grid>(container);
            double width=chart.ActualWidth-4, height=chart.ActualHeight-4;
            if(width<1 || height<1) return;
            if(series.Count==0)
            {
                Get<Path>(prefix+"Area").Data=Get<Path>(prefix+"Line").Data=null;
                return;
            }
            var points=series.Select(p=>new Point(2+width*(1-(at-p.X)/60),2+height*(1-p.Y/100))).ToArray();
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
            private readonly Border chip;
            private static readonly Brush Mint=Color("#E4F6EF"),Sky=Color("#EAF2FF"),Muted=Color("#F1F5F6"),Gold=Color("#FFF2DB");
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
                if(logo.Source!=null) Root.Children.Add(logo);
                else
                {
                    var initial=new TextBlock { Text=g.Name.Length==0?"·":System.Globalization.StringInfo.GetNextTextElement(g.Name).ToUpperInvariant(),
                        Foreground=Green,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.Bold };
                    Root.Children.Add(new Border {Child=initial,Background=Mint,CornerRadius=new CornerRadius(6),Width=24,Height=24,HorizontalAlignment=HorizontalAlignment.Left});
                }
                name=Label(0,false); name.Margin=new Thickness(33,0,5,0);name.HorizontalAlignment=HorizontalAlignment.Stretch;
                name.FontSize=14;name.ToolTip=g.Path;
                ram=Label(1,true);cp=Label(2,true);state=Label(3,false);
                Root.Children.Remove(state);
                chip=new Border {Child=state,CornerRadius=new CornerRadius(7),HorizontalAlignment=HorizontalAlignment.Center,
                    VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(9,3,9,3)};
                Grid.SetColumn(chip,3);
                Root.Children.Add(chip);
                action=new Button {Padding=new Thickness(8,0,8,0),Height=28,MinWidth=58,HorizontalAlignment=HorizontalAlignment.Center};
                action.Click+=delegate{click(current);};Grid.SetColumn(action,4);Root.Children.Add(action);
            }
            internal bool Render(Group g,Engine engine,string filter)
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
                string label=state.Text;
                bool safe=label.Contains("保护") || label=="刚离开前台";
                bool changed=label.Contains("降载") || label.Contains("节流") || label=="复测中";
                bool attention=label=="回升冷却" || label=="恢复重试" || label=="读写繁忙" || label=="音频状态未知";
                state.Foreground=safe?Blue:changed?Green:attention?Amber:Gray;
                chip.Background=safe?Sky:changed?Mint:attention?Gold:Muted;
                string tip;
                switch(label)
                {
                    case "回升冷却": tip="部分进程的工作集快速回升，这些进程的整理间隔已延长至 30 分钟。";break;
                    case "整理冷却": tip="已整理过的进程至少 5 分钟内不再重复整理。";break;
                    case "复测中": tip="约 30 秒后再次检查工作集变化，结果见调节记录。";break;
                    case "刚离开前台": tip="切到后台后保护约 12 秒，立即减压也会跳过。";break;
                    case "观察中": tip="先观察约 12 秒，避免调节临时启动的程序。";break;
                    case "已排除": tip="已按完整路径排除，可在调节设置中管理。";break;
                    case "音频保护": tip="检测到活跃音频会话，暂停对该应用的操作。";break;
                    case "读写繁忙": tip="应用读写达到 4 MiB/s，暂时跳过。";break;
                    default: tip=changed?"切回前台会撤销 CPU 调整。":"应用状态随采样更新。";break;
                }
                chip.ToolTip=tip+(g.IoRate>=0?"\n当前读写约 "+(g.IoRate/1048576).ToString("0.00")+" MiB/s":"");
                bool off=engine.Excluded.Contains(g.Path);
                action.Content=off?"加入":"排除";
                action.ToolTip=off?"重新参与自动调节":"长期排除此应用，并撤销已有 CPU 调整";
                bool match=filter.Length==0 || title.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0 ||
                    g.Name.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0 || label.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0;
                Root.Visibility=match?Visibility.Visible:Visibility.Collapsed;
                return match;
            }
        }
    }
}
