using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Island.Core;

namespace Island.UI;

internal enum Glyph { Sun, Partly, Cloud, Rain, Snow, Fog, Storm, Timer, Stopwatch, Music, Volume, Battery, Settings, Back, Refresh, Pin, Location, Play, Pause, Reset, Stop, Flag, Delete, Mouse, Close, Pc, Cpu, Ram, Gpu, Bluetooth, Pencil, Grip }

internal static class IslandGlyph
{
    private const string CloudOutline = "M5.6,17.2 C3.2,17.2 2,15.7 2,13.7 C2,11.8 3.3,10.3 5.2,10 C5.8,7.4 7.8,5.9 10.3,5.9 C13,5.9 15.1,7.7 15.5,10.2 C17.6,10.2 19,11.8 19,13.8 C19,15.7 17.5,17.2 15.4,17.2 Z";
    private static readonly IReadOnlyDictionary<Glyph, Geometry> Shapes = new Dictionary<Glyph, string>
    {
        [Glyph.Pencil] = "M4,20 L5,15 L16,4 Q17,3 18,4 L20,6 Q21,7 20,8 L9,19 Z M14.5,5.5 L18.5,9.5",
        [Glyph.Grip] = "M5,9 H19 M5,15 H19",
        [Glyph.Sun] = "M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12 M12,2.5 V5 M12,19 V21.5 M2.5,12 H5 M19,12 H21.5 M5.2,5.2 L7,7 M17,17 L18.8,18.8 M18.8,5.2 L17,7 M7,17 L5.2,18.8",
        [Glyph.Partly] = "M11,5 A3.5,3.5 0 0 1 17.5,8 M15,2 V3 M20,5 L21,4 M21,9 H23 " + CloudOutline,
        [Glyph.Cloud] = CloudOutline,
        [Glyph.Rain] = CloudOutline + " M7,20 L6,22 M11,20 L10,22 M15,20 L14,22",
        [Glyph.Snow] = "M12,3 V21 M4.2,7.5 L19.8,16.5 M4.2,16.5 L19.8,7.5 M10,5 L12,7 L14,5 M10,19 L12,17 L14,19 M5,10 L8,9 L7,6 M17,18 L16,15 L19,14 M7,18 L8,15 L5,14 M19,10 L16,9 L17,6",
        [Glyph.Fog] = "M5,12 C5,10 6.5,8.5 8.5,8.5 C9.2,5.3 14.8,4.2 16.3,8.5 C18,8.2 19.5,9.8 19.5,12 M3,15 H21 M6,18 H18 M9,21 H15",
        [Glyph.Storm] = "M6,16 C2,16 1.8,10 6,9.7 C7,5 14.5,4.4 15.7,10 C20.8,9.8 20.5,16 16.3,16 M12,13 L9.4,18 H12.2 L11,22 L15,16.5 H12.5 Z",
        [Glyph.Timer] = "M20,13 A8,8 0 1 1 4,13 A8,8 0 1 1 20,13 M12,8.5 V13 L15,15 M9,2 H15",
        [Glyph.Stopwatch] = "M20,13.5 A8,8 0 1 1 4,13.5 A8,8 0 1 1 20,13.5 M12,10 V14 M9.5,2.2 H14.5 M12,2.2 V5 M18,5.5 L20,3.5",
        [Glyph.Music] = "M9,17 V6 L20,3.5 V14.5 M9,17 C9,19 6,21 4,19.7 C2.5,18.1 5.7,15.7 9,17 M20,14.5 C20,16.9 17,18.3 15.1,17.1 C13.5,15.7 16.8,13.2 20,14.5 M9,9 L20,6.5",
        [Glyph.Volume] = "M3,9 H7 L12,5 V19 L7,15 H3 Z M15.5,8.5 C18,10 18,14 15.5,15.5 M18.5,5.5 C22,9 22,15 18.5,18.5",
        [Glyph.Battery] = "M3,7 H19 Q21,7 21,9 V15 Q21,17 19,17 H3 Q1,17 1,15 V9 Q1,7 3,7 Z M23,10 V14 M4,12 H15",
        [Glyph.Settings] = "M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 M10,2 H14 L15,5 L18,6 L21,6 L22,10 L20,12 L20,14 L22,16 L20,20 L17,19 L15,20 L14,22 H10 L9,20 L7,19 L4,20 L2,16 L4,14 L4,12 L2,10 L4,6 L7,6 L9,5 Z",
        [Glyph.Back] = "M14.5,5.5 L8,12 L14.5,18.5",
        [Glyph.Refresh] = "M20,10 A8,8 0 1 0 19,17 M20,4 V10 H14",
        [Glyph.Pin] = "M14,3 L21,10 L18,11 L15,14 L14,18 L6,10 L10,9 L13,6 Z M10,14 L4,20",
        [Glyph.Location] = "M18,10 A6,6 0 1 0 6,10 C6,14 12,20 12,20 C12,20 18,14 18,10 Z M14,10 A2,2 0 1 1 10,10 A2,2 0 1 1 14,10",
        [Glyph.Play] = "M8,5 L19,12 L8,19 Z",
        [Glyph.Pause] = "M8.5,5 V19 M15.5,5 V19",
        [Glyph.Reset] = "M4,10 A8,8 0 1 1 5,17 M4,4 V10 H10",
        [Glyph.Stop] = "M7,7 H17 V17 H7 Z",
        [Glyph.Flag] = "M6,21 V4 C10,1 14,7 19,4 V14 C14,17 10,11 6,14",
        [Glyph.Delete] = "M9,5 H21 V19 H9 L2,12 Z M12,9 L17,15 M17,9 L12,15",
        [Glyph.Mouse] = "M12,22 C7.9,22 5,19 5,15 V9 C5,5 7.9,2 12,2 C16.1,2 19,5 19,9 V15 C19,19 16.1,22 12,22 Z M12,6 V10",
        [Glyph.Pc] = "M2.5,12 H7 L10,5 L14,19 L17,12 H21.5",
        [Glyph.Cpu] = "M6,6 H18 V18 H6 Z M9,9 H15 V15 H9 Z M8,2.5 V6 M12,2.5 V6 M16,2.5 V6 M8,18 V21.5 M12,18 V21.5 M16,18 V21.5 M2.5,8 H6 M2.5,12 H6 M2.5,16 H6 M18,8 H21.5 M18,12 H21.5 M18,16 H21.5",
        [Glyph.Ram] = "M3,6 H21 V16 H14 L12,18 L10,16 H3 Z M7,10 H9 V13 H7 Z M15,10 H17 V13 H15 Z M6,16 V19 M18,16 V19",
        [Glyph.Gpu] = "M4,6 H21 V17 H4 Z M4,4 V20 M9,17 V19 H16 V17 M16,11.5 A3.5,3.5 0 1 1 9,11.5 A3.5,3.5 0 1 1 16,11.5 M12.5,10 V13",
        [Glyph.Close] = "M6,6 L18,18 M18,6 L6,18",
        [Glyph.Bluetooth] = "M6,6.5 L17.7,17.4 L12,22 V2 L17.7,6.6 L6,17.5"
    }.ToDictionary(item => item.Key, item => { var shape = Geometry.Parse(item.Value); shape.Freeze(); return shape; });

    public static Viewbox Icon(Glyph glyph, double size, Brush color) => new()
    {
        Width = size, Height = size,
        Child = new Canvas
        {
            Width = 24, Height = 24,
            Children = { new Path
            {
                Data = Shapes[glyph], Stroke = color,
                Fill = glyph == Glyph.Play ? color : null,
                StrokeThickness = glyph == Glyph.Pause ? 3 : 1.65,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            } }
        }
    };

    public static Glyph Weather(int code) => code switch
    {
        0 => Glyph.Sun, 1 or 2 => Glyph.Partly, 45 or 48 => Glyph.Fog, >= 95 => Glyph.Storm,
        >= 71 and <= 77 or 85 or 86 => Glyph.Snow, >= 51 and <= 67 or >= 80 and <= 82 => Glyph.Rain, _ => Glyph.Cloud
    };

    public static (Glyph Icon, string Accent) Section(HubSection section) => section switch
    {
        HubSection.Weather => (Glyph.Partly, "#91D4FC"), HubSection.Timer => (Glyph.Timer, "#F8BD81"),
        HubSection.Stopwatch => (Glyph.Stopwatch, "#9DE6BB"), HubSection.Music => (Glyph.Music, "#F6A7C2"),
        HubSection.Volume => (Glyph.Volume, "#ABC3FA"), HubSection.Battery => (Glyph.Battery, "#C2DE9C"),
        HubSection.Pc => (Glyph.Pc, "#9BCFDC"), HubSection.Mouse => (Glyph.Mouse, "#ADE6CC"), HubSection.Timely => (Glyph.Flag, "#C0DE9B"),
        HubSection.Bluetooth => (Glyph.Bluetooth, "#9BC7FF"),
        _ => (Glyph.Settings, "#CBD1DE")
    };
}
