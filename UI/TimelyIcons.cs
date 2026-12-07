using System.Windows.Media;
using System.Windows.Shapes;

namespace Island.UI;

internal static class TimelyIcons
{
    // Subject geometry from Timely/src/SubjectIcons.cs.
    private static readonly Geometry Fallback = Freeze("M3 4H21V20H3Z M7 8H17 M7 12H17 M7 16H13");
    private static readonly Dictionary<string, Geometry> Subjects = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Разговор о важном"] = Freeze("M3 4H21V16H11L6 21V16H3Z M7 8H17 M7 12H14"),
        ["Технология"] = Freeze("M14 7L19 2L22 5L17 10 M13 8L4 17L4 20L7 20L16 11 M3 4L6 3L10 7L7 10Z M15 14L21 20"),
        ["Английский язык"] = Freeze("M2 5H22V19H2Z M5 15V9H9 M5 12H8 M12 15V9L17 15V9"),
        ["История"] = Freeze("M2 7L12 2L22 7Z M3 21H21 M5 18H19 M7 8V17 M12 8V17 M17 8V17"),
        ["Алгебра"] = Freeze("M3 6H11 M7 2V10 M15 8H22 M15 13H22 M15 17H22 M4 15L10 21 M10 15L4 21"),
        ["Родной язык"] = Freeze("M3 5H21V17H11L6 21V17H3Z M7 13L10 8L13 13 M8 12H12 M16 9H18 M16 13H18"),
        ["Русский язык"] = Freeze("M3 18L8 6L13 18 M5 14H11 M16 6V18H19C23 18 23 12 19 12H16"),
        ["Литература"] = Freeze("M12 6C9 3 6 3 2 4V19C6 18 9 18 12 21C15 18 18 18 22 19V4C18 3 15 3 12 6Z M12 6V21"),
        ["Физкультура"] = Freeze("M3 9V15 M6 6V18 M18 6V18 M21 9V15 M6 12H18"),
        ["Физика"] = Freeze("M5 5C8 2 20 14 20 18C18 24 1 7 5 5Z M19 5C16 2 4 14 4 18C6 24 23 7 19 5Z M12 11V13"),
        ["ИЗО"] = Freeze("M12 3C6 3 2 7 2 12C2 18 8 21 12 21C15 21 15 18 14 17C13 15 15 14 17 14H19C24 14 22 3 12 3Z M6 11H7 M9 7H10 M14 7H15 M18 10H19"),
        ["География"] = Freeze("M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12Z M2 12H22 M12 2C6 6 6 18 12 22C18 18 18 6 12 2Z"),
        ["Геометрия"] = Freeze("M3 20L20 3V20Z M10 17L17 10V17Z M7 20V18 M13 20V18"),
        ["Биология"] = Freeze("M4 20L17 7 M7 17C2 13 5 4 21 3C20 17 14 21 7 17Z"),
        ["ТВИС"] = Freeze("M3 3V21H22 M7 17V12H10V17Z M13 17V8H16V17Z M19 17V4H22V17Z"),
        ["Башкирский язык"] = Freeze("M4 18H20 M7 18V11L12 6L17 11V18 M12 6V2 M10 18V14H14V18"),
        ["Информатика"] = Freeze("M2 4H22V17H2Z M12 17V21 M7 21H17 M8 8L6 10L8 12 M16 8L18 10L16 12"),
        ["Музыка"] = Freeze("M9 18V5L21 2V15 M9 17C6 14 2 17 3 20C4 23 9 21 9 18 M21 14C18 11 14 14 15 17C16 20 21 18 21 15"),
        ["Родная литература"] = Freeze("M5 3H20V21H5C2 21 2 16 5 16H20 M5 3C3 3 3 5 3 7V18 M8 3V12L11 10L14 12V3"),
    };

    public static Path Icon(string subject, double size, Brush tint) => new()
    {
        Data = Subjects.GetValueOrDefault(subject, Fallback), Width = size, Height = size,
        Stretch = Stretch.Uniform, Stroke = tint, StrokeThickness = size < 20 ? 1.2 : 1.65,
        StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
    };

    private static Geometry Freeze(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
