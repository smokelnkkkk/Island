using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace Timely
{
    internal sealed class TimelyUi
    {
        private static readonly ControlTemplate ButtonTemplate = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                               xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
                <Border x:Name='face' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                        BorderThickness='1' CornerRadius='11' Padding='{TemplateBinding Padding}'>
                    <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                </Border>
                <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='face' Property='Opacity' Value='0.8'/></Trigger>
                    <Trigger Property='IsPressed' Value='True'><Setter TargetName='face' Property='Opacity' Value='0.65'/></Trigger>
                    <Trigger Property='IsEnabled' Value='False'><Setter TargetName='face' Property='Opacity' Value='0.4'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>");

        public static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        public static readonly string[] Days = { "Понедельник", "Вторник", "Среда", "Четверг", "Пятница" };
        public static readonly Brush Text = Brush("#FFFFF8EE");
        public static readonly Brush Muted = Brush("#FFDCCABA");
        public static readonly Brush Quiet = Brush("#FFBFAE9F");
        public static readonly Brush Edge = Brush("#33FFF1E3");
        public readonly Brush Accent;
        public readonly Brush Selected;
        public readonly Brush Base;

        public TimelyUi(GlassSettings appearance)
        {
            Accent = new SolidColorBrush(GlassView.GlassColor("#FFFFD49E", "#FFDDE9FA", appearance, false));
            Selected = new SolidColorBrush(GlassView.GlassColor("#926F492F", "#92505D72", appearance, false));
            Base = new SolidColorBrush(GlassView.GlassColor("#FF211A17", "#FF191E28", appearance, false));
        }

        public Button Button(string label, Action click, bool selected = false)
        {
            var button = new Button
            {
                Content = label, Template = ButtonTemplate, Foreground = selected ? Base : Text, BorderBrush = Edge,
                Background = selected ? Accent : Brush("#20FFF1DB"), FontSize = 13,
                Padding = new Thickness(12, 8, 12, 8), Cursor = System.Windows.Input.Cursors.Hand
            };
            button.Click += delegate { click(); };
            return button;
        }

        public static TextBlock Label(string value, double size = 14, Brush foreground = null, bool bold = false)
        {
            return new TextBlock
            {
                Text = value, FontSize = size, Foreground = foreground ?? Text,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static Border Card(UIElement child, Brush paint, double padding = 12, double radius = 16)
        {
            return new Border
            {
                Child = child, Background = paint, BorderBrush = Edge, BorderThickness = new Thickness(1),
                Padding = new Thickness(padding), CornerRadius = new CornerRadius(radius)
            };
        }

        public static Brush Brush(string hex)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
    }
}
