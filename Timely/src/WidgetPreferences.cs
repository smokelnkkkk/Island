using System;
using System.IO;
using System.Runtime.Serialization;
using System.Xml;

namespace Timely
{
    [DataContract]
    internal sealed class WidgetPreferences
    {
        [DataMember(Name = "left")] public double Left;
        [DataMember(Name = "top")] public double Top;
        [DataMember(Name = "width")] public double Width;
        [DataMember(Name = "height")] public double Height;
        [DataMember(Name = "clearGlass")] public bool ClearGlass { get; set; }

        private static readonly string DefaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Timely", "widget.json");
        private string filePath;

        public static WidgetPreferences Load(string path = null)
        {
            path = path ?? DefaultPath;
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    var preferences = JsonData.Read<WidgetPreferences>(stream) ?? new WidgetPreferences();
                    preferences.filePath = path;
                    return preferences;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SerializationException) { }
            catch (XmlException) { }
            return new WidgetPreferences { filePath = path };
        }

        public void Save()
        {
            string path = filePath ?? DefaultPath;
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var stream = File.Create(temporary))
                {
                    JsonData.Write(stream, this);
                    stream.Flush(true);
                }
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
