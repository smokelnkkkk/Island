using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Island.Core;

namespace Island.UI;

internal sealed class TimePicker : Border
{
    internal const double PickerWidth = 108;
    private static readonly Brush Field = Ui.Brush("#25272E");
    private static readonly Brush Hover = Ui.Brush("#2D303A");
    private static readonly Brush Selected = Ui.Brush("#343F56");
    private static readonly Brush Error = Ui.Brush("#ED9A9D");

    private readonly TextBox[] segments;
    private readonly Button open;
    private Popup? popup;
    private TimeOnly value;
    private int active, digits;
    private bool invalid, acceptedPopup;
    private (string Hour, string Minute) beforePopup;

    public TimeOnly Value
    {
        get => value;
        set { this.value = value; CancelEdit(); }
    }
    public event Action<TimeOnly>? ValueChanged;
    internal FrameworkElement? PopupSurface => popup is { IsOpen: true, Child: FrameworkElement surface } ? surface : null;

    public TimePicker(TimeOnly initial, string label)
    {
        Width = PickerWidth;
        Height = 34;
        VerticalAlignment = VerticalAlignment.Center;
        CornerRadius = new(10);
        Padding = new(6, 0, 3, 0);
        BorderThickness = new(1);
        AutomationProperties.SetName(this, label);
        segments = [Segment(label + " · часы"), Segment(label + " · минуты")];
        segments[0].TextAlignment = TextAlignment.Right;
        segments[1].TextAlignment = TextAlignment.Left;
        var colon = Ui.Text(":", 15, Ui.Muted, true);
        colon.FontFamily = new("Consolas");
        colon.VerticalAlignment = VerticalAlignment.Center;
        open = Ui.Button("", OpenPopup);
        open.Width = 26; open.MinWidth = 0; open.MinHeight = 0; open.Height = 26;
        open.Padding = new(3); open.Margin = new(4, 0, 0, 0);
        open.Background = Brushes.Transparent;
        open.BorderBrush = Brushes.Transparent;
        open.Content = IslandGlyph.Icon(Glyph.Timer, 15, Ui.Muted);
        open.ToolTip = "Выбрать время";
        AutomationProperties.SetName(open, label + " · открыть выбор времени");
        Child = Ui.Horizontal(segments[0], colon, segments[1], open);
        for (var i = 0; i < 2; i++)
        {
            var index = i;
            var box = segments[i];
            box.GotKeyboardFocus += (_, _) => { active = index; digits = 0; box.SelectAll(); };
            box.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (box.IsKeyboardFocused) return;
                Select(index);
                e.Handled = true;
            };
            box.PreviewTextInput += (_, e) => { Type(index, e.Text); e.Handled = true; };
            DataObject.AddPastingHandler(box, (_, e) =>
            {
                if (e.DataObject.GetData(DataFormats.UnicodeText) is string content) Paste(index, content);
                e.CancelCommand();
            });
        }
        PreviewKeyDown += FieldKey;
        PreviewMouseWheel += (_, e) =>
        {
            if (!IsKeyboardFocusWithin) return;
            Adjust(e.Delta > 0 ? 1 : -1); e.Handled = true;
        };
        IsKeyboardFocusWithinChanged += (_, _) =>
        {
            Paint();
            if (!IsKeyboardFocusWithin)
                Dispatcher.BeginInvoke(() =>
                {
                    if (!IsKeyboardFocusWithin && popup?.IsOpen != true && !Commit()) CancelEdit();
                }, DispatcherPriority.Input);
        };
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                if (popup?.IsOpen == true) popup.IsOpen = false;
                CancelEdit();
            }
            Paint();
        };
        MouseEnter += (_, _) => Paint();
        MouseLeave += (_, _) => Paint();
        Unloaded += (_, _) => { if (popup?.IsOpen == true) popup.IsOpen = false; };
        Value = initial;
    }

    private static TextBox Segment(string label)
    {
        var content = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        content.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        content.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        var box = new TextBox
        {
            Template = new ControlTemplate(typeof(TextBox)) { VisualTree = content },
            FontFamily = new("Consolas"), FontSize = 15, FontWeight = FontWeights.SemiBold,
            Foreground = Ui.Ink, Background = Brushes.Transparent, CaretBrush = Ui.Ink, SelectionBrush = Selected,
            HorizontalContentAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Width = 25, Height = 23,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new(0), MaxLength = 2
        };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private void FieldKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            Select(e.Key == Key.Left ? 0 : 1);
        }
        else if (e.Key is Key.Up or Key.Down)
        {
            Adjust(e.Key == Key.Up ? 1 : -1);
        }
        else if (e.Key == Key.Enter && segments.Any(box => box.IsKeyboardFocused))
        {
            if (Commit()) Select(active);
        }
        else if (e.Key == Key.Escape) CancelEdit();
        else if (e.Key is Key.Back or Key.Delete && segments.Any(box => box.IsKeyboardFocused))
        {
            SetPart(active, 0); Select(active);
        }
        else return;
        e.Handled = true;
    }

    internal void Type(int index, string text)
    {
        if (text == ":") { Select(1); return; }
        if (text.Length == 0) return;
        if (text.Length != 1) { Paste(index, text); return; }
        if (!char.IsAsciiDigit(text[0])) return;
        var number = text[0] - '0';
        if (digits == 0)
        {
            SetPart(index, number);
            digits = 1;
            segments[index].Select(1, 1);
            return;
        }

        var previous = int.Parse(segments[index].Text, CultureInfo.InvariantCulture);
        SetPart(index, previous % 10 * 10 + number);
        if (!invalid && index == 0) Select(1);
        else { digits = 0; segments[index].SelectAll(); }
    }

    internal void Paste(int index, string text)
    {
        if (TimePickerValue.TryParse(text, out var parsed))
        {
            SetPart(0, parsed.Hour); SetPart(1, parsed.Minute);
        }
        else if (TimePickerValue.Part(text.Trim(), index == 0 ? 23 : 59, out var part)) SetPart(index, part);
        else { invalid = true; Paint(); }
        Select(index);
    }

    private void Select(int index)
    {
        active = index;
        digits = 0;
        segments[index].Focus();
        segments[index].SelectAll();
    }

    private void SetPart(int index, int part)
    {
        segments[index].Text = part.ToString("00", CultureInfo.InvariantCulture);
        invalid = !Read(out _);
        Paint();
    }

    private bool Read(out TimeOnly time) => TimePickerValue.TryParse($"{segments[0].Text}:{segments[1].Text}", out time);

    internal bool Commit()
    {
        if (invalid || !Read(out var time)) { invalid = true; Paint(); return false; }
        if (value == time) return true;
        Value = time;
        ValueChanged?.Invoke(time);
        return true;
    }

    internal void CancelEdit()
    {
        segments[0].Text = value.Hour.ToString("00", CultureInfo.InvariantCulture);
        segments[1].Text = value.Minute.ToString("00", CultureInfo.InvariantCulture);
        invalid = false;
        digits = 0;
        Paint();
    }

    private void Paint()
    {
        Background = !IsEnabled ? Ui.Resource("Panel") : popup?.IsOpen == true || IsMouseOver ? Hover : Field;
        BorderBrush = invalid ? Error : IsKeyboardFocusWithin || popup?.IsOpen == true ? Ui.Accent : Ui.Resource("Stroke");
        Opacity = IsEnabled ? 1 : .55;
        if (segments is null) return;
        foreach (var box in segments) box.Foreground = invalid ? Error : Ui.Ink;
        ToolTip = invalid ? "Введите часы от 00 до 23 и минуты от 00 до 59" : null;
    }

    internal void Adjust(int delta)
    {
        var range = active == 0 ? 24 : 60;
        var part = TimePickerValue.Part(segments[active].Text, range - 1, out var n) ? n : active == 0 ? value.Hour : value.Minute;
        SetPart(active, (part + delta + range) % range);
        Select(active);
    }

    internal void OpenPopup()
    {
        if (popup?.IsOpen == true) return;
        if (invalid) CancelEdit();
        beforePopup = (segments[0].Text, segments[1].Text);
        acceptedPopup = false;
        var root = new StackPanel { Width = 180, Margin = new(7), Focusable = true };
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var lists = new WheelColumn[2];
        var current = new int[2];
        Read(out var draft);
        current[0] = draft.Hour; current[1] = draft.Minute;

        void Pick(int index, int selection, bool animate)
        {
            active = index;
            current[index] = selection;
            SetPart(index, selection);
            lists[index].Highlight(selection, animate);
        }

        for (var i = 0; i < 2; i++)
        {
            var index = i;
            var label = Ui.Text(i == 0 ? "Часы" : "Минуты", 12, Ui.Muted);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new(0, 1, 0, 4);
            var list = lists[i] = new WheelColumn(i == 0 ? 24 : 60, item => Pick(index, item, true));
            list.PreviewMouseWheel += (_, e) =>
            {
                Pick(index, Math.Clamp(current[index] + (e.Delta > 0 ? -1 : 1), 0, list.Count - 1), true);
                e.Handled = true;
            };
            Ui.At(columns, new StackPanel { Children = { label, list }, Margin = new(2, 0, 2, 0) }, 0, i);
        }
        root.Children.Add(columns);

        void Confirm()
        {
            if (!Commit()) return;
            acceptedPopup = true;
            popup!.IsOpen = false;
        }

        var apply = Ui.Button("Готово", Confirm, true);
        apply.Margin = new(0, 5, 0, 0);
        root.Children.Add(apply);
        var chrome = new Border { Background = Ui.Brush("#23262F"), BorderBrush = Ui.Resource("Stroke"), BorderThickness = new(1), CornerRadius = new(13), Child = root };
        chrome.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape: popup!.IsOpen = false; break;
                case Key.Enter: Confirm(); break;
                case Key.Left: active = 0; break;
                case Key.Right: active = 1; break;
                case Key.Up: Pick(active, Math.Max(0, current[active] - 1), true); break;
                case Key.Down: Pick(active, Math.Min(lists[active].Count - 1, current[active] + 1), true); break;
                default: return;
            }
            e.Handled = true;
        };

        popup = new Popup
        {
            PlacementTarget = this, Placement = PlacementMode.Bottom, VerticalOffset = 4, AllowsTransparency = true,
            StaysOpen = false, PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None, Child = chrome
        };
        popup.Opened += (_, _) =>
        {
            Paint();
            root.Focus();
            root.Dispatcher.BeginInvoke(() =>
            {
                if (popup?.IsOpen != true) return;
                lists[0].Highlight(current[0], false);
                lists[1].Highlight(current[1], false);
            }, DispatcherPriority.Loaded);
        };
        popup.Closed += (_, _) =>
        {
            if (!acceptedPopup)
            {
                segments[0].Text = beforePopup.Hour; segments[1].Text = beforePopup.Minute;
                invalid = false; digits = 0;
            }
            if (Keyboard.FocusedElement is not FrameworkElement focused || !focused.IsVisible ||
                ReferenceEquals(focused, root) || focused is DependencyObject child && chrome.IsAncestorOf(child))
                Select(active);
            Paint();
        };
        popup.IsOpen = true;
    }

    private sealed class WheelColumn : ScrollViewer
    {
        private const double RowHeight = 28;
        private const int VisibleRows = 5;
        private readonly Button[] items;
        private int selected = -1;
        public int Count => items.Length;

        private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register("Offset", typeof(double),
            typeof(WheelColumn), new PropertyMetadata(0d, (d, e) => ((WheelColumn)d).ScrollToVerticalOffset((double)e.NewValue)));

        public WheelColumn(int count, Action<int> choose)
        {
            Height = VisibleRows * RowHeight;
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            CanContentScroll = false;
            Focusable = false;
            var rows = new StackPanel { Margin = new(0, 2 * RowHeight, 0, 2 * RowHeight) };
            items = new Button[count];
            for (var i = 0; i < count; i++)
            {
                var number = i;
                var button = items[i] = Ui.Button(i.ToString("00", CultureInfo.InvariantCulture), () => choose(number));
                button.Height = RowHeight; button.MinHeight = 0; button.Padding = new(2); button.Margin = new(2, 0, 2, 0);
                button.FontFamily = new("Consolas"); button.FontSize = 15;
                button.Background = Brushes.Transparent; button.BorderBrush = Brushes.Transparent;
                rows.Children.Add(button);
            }
            Content = rows;
        }

        public void Highlight(int selection, bool animate)
        {
            if (selected >= 0) { items[selected].Background = Brushes.Transparent; items[selected].BorderBrush = Brushes.Transparent; }
            items[selection].Background = Selected;
            items[selection].BorderBrush = Ui.Brush("#687C9F");
            selected = selection;
            var target = selection * RowHeight;
            var from = VerticalOffset;
            BeginAnimation(OffsetProperty, null);
            SetValue(OffsetProperty, target);
            if (animate && SystemParameters.ClientAreaAnimation)
                BeginAnimation(OffsetProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(155))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else ScrollToVerticalOffset(target);
        }
    }
}
