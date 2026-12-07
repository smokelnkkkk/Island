using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Timely
{
    internal sealed class GlassControls
    {
        private sealed class SlidingSwitch : ToggleButton
        {
            public override void OnApplyTemplate()
            {
                base.OnApplyTemplate();
                Slide(this, false);
            }
        }

        private static readonly ResourceDictionary Templates = LoadTemplates();
        public readonly SolidColorBrush Accent = new SolidColorBrush();
        public readonly SolidColorBrush DarkText = new SolidColorBrush();
        public readonly SolidColorBrush Base = new SolidColorBrush();
        public readonly SolidColorBrush Popup = new SolidColorBrush();
        public readonly SolidColorBrush Fill = new SolidColorBrush();
        public readonly SolidColorBrush Field = new SolidColorBrush();
        public readonly SolidColorBrush Edge = new SolidColorBrush();
        public readonly LinearGradientBrush CardLayer = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        private readonly TimelyUi ui;
        public bool Animate { get; private set; }

        public GlassControls(GlassSettings appearance)
        {
            ui = new TimelyUi(appearance);
            CardLayer.GradientStops = Stops();
            Apply(appearance);
        }

        public void Apply(GlassSettings appearance)
        {
            Animate = appearance.Animate && SystemParameters.ClientAreaAnimation;
            Accent.Color = GlassView.GlassColor("#FFFFD49E", "#FFDDE9FA", appearance, false);
            DarkText.Color = Color.FromRgb(28, 23, 21);
            Base.Color = Tone("#FF231C1A", "#FF1D2330", appearance, 0.20);
            Popup.Color = Tone("#FF382D28", "#FF303948", appearance, 0.24);
            Fill.Color = Color.FromArgb(34, Accent.Color.R, Accent.Color.G, Accent.Color.B);
            Field.Color = Color.FromArgb(88, Base.Color.R, Base.Color.G, Base.Color.B);
            Edge.Color = Color.FromArgb(76, Accent.Color.R, Accent.Color.G, Accent.Color.B);
            CardLayer.GradientStops[0].Color = Color.FromArgb(48, Accent.Color.R, Accent.Color.G, Accent.Color.B);
            CardLayer.GradientStops[1].Color = Color.FromArgb(17, Accent.Color.R, Accent.Color.G, Accent.Color.B);
        }

        private static GradientStopCollection Stops()
        {
            return new GradientStopCollection { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Transparent, 1) };
        }

        private static Color Tone(string amber, string clear, GlassSettings appearance, double blend)
        {
            var baseline = (Color)ColorConverter.ConvertFromString(appearance.Clear ? clear : amber);
            Color tint;
            if (appearance.Clear || !GlassView.TryTint(appearance.Tint, out tint) ||
                string.Equals(appearance.Tint, "#D58B50", StringComparison.OrdinalIgnoreCase))
                return baseline;
            return Color.FromRgb(Mix(baseline.R, tint.R, blend), Mix(baseline.G, tint.G, blend), Mix(baseline.B, tint.B, blend));
        }

        private static byte Mix(byte start, byte end, double blend)
        {
            return (byte)(start * (1 - blend) + end * blend);
        }

        public Button Button(string label, Action click, bool selected = false)
        {
            var button = ui.Button(label, click);
            button.Padding = new Thickness(12, 8, 12, 8);
            Mark(button, selected);
            button.MouseEnter += delegate { Fade(button, 0.84); };
            button.MouseLeave += delegate { Fade(button, 1); };
            return button;
        }

        public void Mark(Button button, bool selected)
        {
            button.Background = selected ? Accent : Fill;
            button.BorderBrush = Edge;
            button.Foreground = selected ? DarkText : TimelyUi.Text;
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetItemStatus(button, selected ? "Выбрано" : "");
        }

        public Border Card(UIElement contents, double padding = 14)
        {
            var card = TimelyUi.Card(contents, CardLayer, padding, 16);
            card.BorderBrush = Edge;
            return card;
        }

        public TextBox Input(string value, string label, Action<string> change, int limit = 100)
        {
            var text = new TextBox
            {
                Text = value ?? "", MaxLength = limit
            };
            Skin(text);
            AutomationProperties.SetName(text, label);
            text.TextChanged += delegate { change(text.Text); };
            return text;
        }

        public ComboBox Dropdown(System.Collections.IEnumerable items, object selected, string label)
        {
            var input = new ComboBox { ItemsSource = items, SelectedItem = selected };
            Skin(input);
            AutomationProperties.SetName(input, label);
            return input;
        }

        public void Skin(TextBox text)
        {
            text.Style = (Style)Templates["GlassField"];
            text.Foreground = TimelyUi.Text;
            text.CaretBrush = Accent;
            text.Background = Field;
            text.BorderBrush = Edge;
            text.SelectionBrush = Fill;
        }

        public void Skin(ComboBox input)
        {
            input.Style = (Style)Templates["GlassDropdown"];
            input.Foreground = TimelyUi.Text;
            input.Background = Field;
            input.BorderBrush = Edge;
            input.Tag = Popup;
            input.MinHeight = 32;
            SetScrollbars(input);
        }

        public void Skin(RadioButton radio)
        {
            radio.Style = (Style)Templates["GlassRadio"];
            radio.Background = Fill;
            radio.BorderBrush = Edge;
            radio.Tag = Accent;
        }

        public void Skin(ContextMenu menu)
        {
            menu.Style = (Style)Templates["GlassMenu"];
            menu.Background = Popup;
            menu.Foreground = TimelyUi.Text;
            menu.BorderBrush = Edge;
            menu.Resources[typeof(MenuItem)] = Templates["GlassMenuItem"];
            menu.Resources[typeof(Separator)] = Templates["GlassSeparator"];
        }

        public ToggleButton Switch(string label, bool enabled, Action<bool> change)
        {
            var toggle = new SlidingSwitch
            {
                Style = (Style)Templates["GlassSwitch"], IsChecked = enabled,
                Width = 45, Height = 25, Background = Fill, BorderBrush = Edge,
                Foreground = TimelyUi.Text, Tag = Accent,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            AutomationProperties.SetName(toggle, label);
            toggle.Checked += delegate { Slide(toggle, Animate); change(true); };
            toggle.Unchecked += delegate { Slide(toggle, Animate); change(false); };
            return toggle;
        }

        private static void Slide(ToggleButton toggle, bool animate)
        {
            var knob = toggle.Template == null ? null : toggle.Template.FindName("Knob", toggle) as System.Windows.Shapes.Ellipse;
            if (knob == null)
                return;
            var position = (TranslateTransform)knob.RenderTransform;
            if (position.IsFrozen)
                knob.RenderTransform = position = position.Clone();
            double previous = position.X;
            double target = toggle.IsChecked == true ? 19 : 0;
            position.BeginAnimation(TranslateTransform.XProperty, null);
            position.X = target;
            if (animate)
                position.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(previous, target,
                    TimeSpan.FromMilliseconds(160)) { FillBehavior = FillBehavior.Stop });
        }

        private void Fade(UIElement element, double target)
        {
            double previous = element.Opacity;
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = target;
            if (Animate)
                element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(previous, target,
                    TimeSpan.FromMilliseconds(130)) { FillBehavior = FillBehavior.Stop });
        }

        public Slider Slider(string label, double value, Action<double> change)
        {
            var input = new Slider { Maximum = 1, Value = value, SmallChange = 0.02, IsMoveToPointEnabled = true };
            Skin(input);
            AutomationProperties.SetName(input, label);
            input.ValueChanged += delegate { change(input.Value); };
            return input;
        }

        public void Skin(Slider slider)
        {
            slider.Style = (Style)Templates["GlassSlider"];
            slider.Foreground = Accent;
            slider.Background = Fill;
        }

        public static void SetScrollbars(FrameworkElement content)
        {
            content.Resources[typeof(ScrollBar)] = Templates["GlassScrollBar"];
        }

        private static ResourceDictionary LoadTemplates()
        {
            using (var stream = typeof(GlassControls).Assembly.GetManifestResourceStream("Timely.GlassControls.xaml"))
                return (ResourceDictionary)XamlReader.Load(stream);
        }
    }
}
