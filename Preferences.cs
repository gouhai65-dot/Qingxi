using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace QingXi
{
    // Saving is explicit. Reading a missing or damaged file never writes a replacement.
    internal sealed class Preferences
    {
        internal int Threshold=85;
        internal bool Memory=true, Cpu=true, CpuSets=true;
        internal HashSet<string> Excluded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private const int MaxEntries=2048, MaxBytes=1024*1024;

        internal Preferences Copy()
        {
            Preferences copy=(Preferences)MemberwiseClone();
            copy.Excluded=new HashSet<string>(Excluded,StringComparer.OrdinalIgnoreCase);
            return copy;
        }

        private static string DefaultFile()
        {
            string dir=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(dir)) throw new DirectoryNotFoundException();
            return Path.Combine(dir,"QingXi","preferences-v1.xml");
        }

        private static bool ValidPath(string value)
        {
            // Match the local, absolute Win32 paths returned by the process scanner.
            if (String.IsNullOrEmpty(value) || value.Length<4 || value.Length>32767 ||
                value[1]!=':' || value[2]!='\\' || value.IndexOf(':',2)>=0 ||
                value.IndexOfAny(new[]{'*','?','"','<','>','|','/'})>=0 ||
                value.Any(Char.IsControl) || value.EndsWith("\\",StringComparison.Ordinal)) return false;
            char drive=Char.ToUpperInvariant(value[0]);
            if (drive<'A' || drive>'Z') return false;
            // Never open or resolve an excluded path. The app may be offline or use a long path.
            return value.Substring(3).Split('\\').All(part=>part.Length>0 &&
                !part.EndsWith(".",StringComparison.Ordinal) && !part.EndsWith(" ",StringComparison.Ordinal));
        }

        private void Validate()
        {
            if (Threshold<75 || Threshold>95 || (!Memory && !Cpu) || Excluded==null ||
                Excluded.Count>MaxEntries || !Excluded.All(ValidPath)) throw new InvalidDataException();
        }

        internal static Preferences Load(out string warning) { return Load(null,out warning); }

        internal static Preferences Load(string file,out string warning)
        {
            warning=null;
            try
            {
                if (file==null) file=DefaultFile();
                XmlDocument xml=new XmlDocument { XmlResolver=null };
                var options=new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit,
                    XmlResolver=null, IgnoreWhitespace=true, MaxCharactersInDocument=MaxBytes };
                using (var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                {
                    if (input.Length<1 || input.Length>MaxBytes) throw new InvalidDataException();
                    using (XmlReader reader=XmlReader.Create(input,options)) xml.Load(reader);
                }
                XmlElement root=xml.DocumentElement;
                if (root==null || root.Name!="preferences" || root.GetAttribute("version")!="1" ||
                    root.Attributes.Count!=5) throw new InvalidDataException();
                var result=new Preferences {
                    Threshold=XmlConvert.ToInt32(root.GetAttribute("threshold")),
                    Memory=XmlConvert.ToBoolean(root.GetAttribute("memory")),
                    Cpu=XmlConvert.ToBoolean(root.GetAttribute("cpu")),
                    CpuSets=XmlConvert.ToBoolean(root.GetAttribute("cpuSets"))
                };
                foreach (XmlNode node in root.ChildNodes)
                {
                    XmlElement entry=node as XmlElement;
                    if (entry==null || entry.Name!="exclude" || entry.Attributes.Count!=1 ||
                        entry.HasChildNodes || result.Excluded.Count>=MaxEntries) throw new InvalidDataException();
                    result.Excluded.Add(entry.GetAttribute("path"));
                }
                result.Validate();
                return result;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException)
            {
                if (file==null) warning="无法定位本机设置目录。请检查设置和排除名单后再继续。";
            }
            catch (Exception)
            {
                warning="无法读取设置，排除名单可能不完整。请检查设置和排除名单后再继续。";
            }
            return new Preferences();
        }

        internal bool Save(out string warning) { return Save(null,out warning); }

        internal bool Save(string file,out string warning)
        {
            warning=null;
            string temp=null;
            try
            {
                Validate();
                file=Path.GetFullPath(file??DefaultFile());
                string directory=Path.GetDirectoryName(file);
                Directory.CreateDirectory(directory);
                string candidate=Path.Combine(directory,".prefs-"+Guid.NewGuid().ToString("N")+".tmp");
                using (var output=new FileStream(candidate,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    temp=candidate;
                    var options=new XmlWriterSettings { Encoding=new UTF8Encoding(false,true), Indent=true };
                    using (XmlWriter writer=XmlWriter.Create(output,options))
                    {
                        writer.WriteStartElement("preferences");
                        writer.WriteAttributeString("version","1");
                        writer.WriteAttributeString("threshold",XmlConvert.ToString(Threshold));
                        writer.WriteAttributeString("memory",XmlConvert.ToString(Memory));
                        writer.WriteAttributeString("cpu",XmlConvert.ToString(Cpu));
                        writer.WriteAttributeString("cpuSets",XmlConvert.ToString(CpuSets));
                        foreach (string path in Excluded.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase))
                        {
                            writer.WriteStartElement("exclude");
                            writer.WriteAttributeString("path",path);
                            writer.WriteEndElement();
                        }
                        writer.WriteEndElement();
                    }
                    if (output.Length>MaxBytes) throw new InvalidDataException();
                    output.Flush(true);
                }
                // Both files are in the same directory. A failed replacement leaves the old file intact.
                if (File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
                temp=null;
                return true;
            }
            catch (InvalidDataException)
            {
                warning="设置值或排除名单无效，未能保存。";
            }
            catch (Exception)
            {
                warning="无法保存设置，请检查本机设置目录的写入权限和可用空间。";
            }
            finally
            {
                if (temp!=null) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return false;
        }
    }
}
