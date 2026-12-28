using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace QingXi
{
    internal static class SettingsDialog
    {
        internal static Preferences Edit(Window owner, Preferences source)
        {
            Preferences edited=source.Copy();
            return Create(owner,edited).ShowDialog()==true ? edited : null;
        }

        // Operate only on the dialog's private copy. The caller decides when to persist it.
        internal static Window Create(Window owner, Preferences edited)
        {
            Window window;
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"))
                window=(Window)XamlReader.Load(stream);
            if (owner!=null)
            {
                window.Owner=owner;
                window.Icon=owner.Icon;
            }
            window.Width=Math.Min(window.Width,SystemParameters.WorkArea.Width-12);
            window.Height=Math.Min(window.Height,SystemParameters.WorkArea.Height-12);

            var memory=(CheckBox)window.FindName("Memory");
            var row=(Grid)window.FindName("ThresholdRow");
            var threshold=(Slider)window.FindName("Threshold");
            var percent=(TextBlock)window.FindName("ThresholdText");
            var cpu=(CheckBox)window.FindName("Cpu");
            var sets=(CheckBox)window.FindName("CpuSets");
            var list=(ListBox)window.FindName("Excluded");
            var title=(TextBlock)window.FindName("ListTitle");
            var empty=(TextBlock)window.FindName("Empty");
            var remove=(Button)window.FindName("Remove");
            var message=(TextBlock)window.FindName("Message");
            var apply=(Button)window.FindName("Apply");
            var normal=message.Foreground;
            var alert=new SolidColorBrush(Color.FromRgb(164,75,9));

            Action refresh=delegate {
                row.IsEnabled=memory.IsChecked==true;
                row.Opacity=row.IsEnabled ? 1 : .5;
                sets.IsEnabled=cpu.IsChecked==true;
                apply.IsEnabled=row.IsEnabled || sets.IsEnabled;
                message.Foreground=apply.IsEnabled ? normal : alert;
                message.Text=apply.IsEnabled ? "设置仅保存在这台电脑上。" : "请至少开启一项调节功能。";
                percent.Text=Math.Round(threshold.Value)+"%";
            };
            Action<Preferences> fill=delegate(Preferences p) {
                memory.IsChecked=p.Memory;
                threshold.Value=p.Threshold;
                cpu.IsChecked=p.Cpu;
                sets.IsChecked=p.CpuSets;
                refresh();
            };
            fill(edited);
            memory.Checked+=delegate { refresh(); };
            memory.Unchecked+=delegate { refresh(); };
            cpu.Checked+=delegate { refresh(); };
            cpu.Unchecked+=delegate { refresh(); };
            threshold.ValueChanged+=delegate { refresh(); };
            ((Button)window.FindName("Defaults")).Click+=delegate { fill(new Preferences()); };

            Action updateList=delegate {
                title.Text="排除名单  ·  "+edited.Excluded.Count;
                list.ItemsSource=edited.Excluded.OrderBy(path=>path,StringComparer.OrdinalIgnoreCase).ToArray();
                empty.Visibility=edited.Excluded.Count==0 ? Visibility.Visible : Visibility.Collapsed;
                remove.IsEnabled=false;
            };
            updateList();
            list.SelectionChanged+=delegate { remove.IsEnabled=list.SelectedItems.Count>0; };
            remove.Click+=delegate {
                foreach (string path in list.SelectedItems.Cast<string>().ToArray()) edited.Excluded.Remove(path);
                updateList();
            };
            apply.Click+=delegate {
                if (!apply.IsEnabled) return;
                edited.Memory=memory.IsChecked==true;
                edited.Cpu=cpu.IsChecked==true;
                edited.CpuSets=sets.IsChecked==true;
                edited.Threshold=(int)Math.Round(threshold.Value);
                window.DialogResult=true;
            };
            return window;
        }
    }
}
