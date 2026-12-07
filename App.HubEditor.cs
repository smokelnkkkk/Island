using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Island.Core;
using Island.UI;

namespace Island;

public partial class App
{
    private bool hubEditing;
    private HubTileGrid? hubTiles;

    private void ToggleHubEditor()
    {
        if (!hubShown || hubPage is not null || hubPreview || hubBlocked) return;
        hubEditing = !hubEditing;
        OpenHub();
        if (!hubEditing && hubLayout?.IsMouseOver != true) ScheduleHubClose();
    }

    private void BuildMainMenu(Grid layout)
    {
        var sections = settings.HubOrder.Where(EnabledSection).ToArray();
        var columns = Columns(sections.Length);
        var slot = Math.Min(83, Math.Max(1, (island.HubWidthLimit - 46) / columns));
        hubTiles = new HubTileGrid(sections, columns, slot, hubEditing, HubMenuMotion,
            section => SectionTile(section, slot), EditorBadge);
        hubBody!.Children.Add(hubTiles);
        hubTiles.DraggingChanged += active =>
        {
            tray.SetHubDragEscape(active);
            if (active) hubClose?.Stop();
        };
        hubTiles.OrderChanged += order =>
        {
            HubGridLayout.MergeOrder(settings.HubOrder, order);
            QueueSettingsSave();
            settingsWindow?.Refresh(settings);
        };

        if (hubEditing)
        {
            BuildHiddenIcons();
            return;
        }

        layout.Background = Brushes.Transparent;
        var pencil = ToolButton(Glyph.Pencil, "Редактировать меню", ToggleHubEditor);
        pencil.MinWidth = pencil.MinHeight = 0;
        pencil.Width = pencil.Height = 25;
        pencil.Padding = new(4);
        pencil.Margin = new(0, -5, -7, 0);
        PlaceCorner(pencil);
        Border? context = null;

        void CloseContext()
        {
            if (context is null) return;
            layout.Children.Remove(context);
            context = null;
        }

        layout.MouseRightButtonUp += (_, e) =>
        {
            for (var element = e.OriginalSource as DependencyObject; element is Visual; element = VisualTreeHelper.GetParent(element))
                if (element is ButtonBase or ScrollBar) return;
            if (context is not null) { CloseContext(); return; }
            var edit = ToolButton(Glyph.Pencil, "Редактировать меню", ToggleHubEditor, showLabel: true);
            edit.HorizontalAlignment = HorizontalAlignment.Stretch;
            context = new Border
            {
                Background = Ui.Brush("#EE242833"), BorderBrush = Ui.Resource("Stroke"), BorderThickness = new(1),
                CornerRadius = new(12), Padding = new(4), Child = edit, Margin = new(0, 24, 0, 0)
            };
            PlaceCorner(context);
            e.Handled = true;
        };
        layout.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (context is not null && e.OriginalSource is Visual visual && !context.IsAncestorOf(visual)) CloseContext();
        };

        void PlaceCorner(FrameworkElement control)
        {
            control.HorizontalAlignment = HorizontalAlignment.Right;
            control.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetRowSpan(control, 2);
            Panel.SetZIndex(control, 5 + layout.Children.Count);
            layout.Children.Add(control);
        }
    }

    private bool HubMenuMotion() => settings.Animations && !economical && SystemParameters.ClientAreaAnimation;

    private FrameworkElement EditorBadge(HubSection section)
    {
        var badge = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new(0, 2, 4, 0)
        };
        var grip = IslandGlyph.Icon(Glyph.Grip, 11, Ui.Muted);
        grip.HorizontalAlignment = HorizontalAlignment.Left;
        grip.Margin = new(0, 0, 5, 0);
        grip.IsHitTestVisible = false;
        var row = Ui.Horizontal(grip);
        if (section != HubSection.Settings)
        {
            var hide = ToolButton(Glyph.Close, "Скрыть: " + SectionName(section), () => SetHubIconHidden(section, true));
            hide.MinWidth = hide.MinHeight = 0;
            hide.Width = hide.Height = 18;
            hide.Padding = new(2);
            hide.Content = IslandGlyph.Icon(Glyph.Close, 11, Ui.Muted);
            row.Children.Add(hide);
        }
        row.VerticalAlignment = VerticalAlignment.Top;
        badge.Children.Add(row);
        if (section == HubSection.Settings) badge.IsHitTestVisible = false;
        return badge;
    }

    private void BuildHiddenIcons()
    {
        var hidden = settings.HubOrder.Where(section => section != HubSection.Settings && settings.HubDisabled.Contains(section) &&
            (section != HubSection.Timely || TimelyAvailable) && (section != HubSection.Mouse || MouseBatteryAvailable));
        var panel = new WrapPanel { Margin = new(0, 4, 0, 5) };
        foreach (var section in hidden)
        {
            var restore = Ui.Button(SectionName(section), () => SetHubIconHidden(section, false));
            restore.Focusable = false;
            restore.MinHeight = 26;
            restore.Padding = new(9, 4, 9, 4);
            restore.Margin = new(0, 0, 4, 4);
            restore.ToolTip = "Вернуть в меню";
            panel.Children.Add(restore);
        }
        if (panel.Children.Count > 0)
        {
            hubBody!.Children.Add(Ui.Text("Скрытые иконки · нажмите, чтобы вернуть", 11, Ui.Muted));
            hubBody.Children.Add(panel);
        }
        var reset = Ui.Button("Восстановить стандартное меню", ResetHubMenu);
        reset.FontSize = 12;
        reset.Focusable = false;
        reset.HorizontalAlignment = HorizontalAlignment.Center;
        reset.Padding = new(9, 4, 9, 4);
        reset.MinHeight = 27;
        reset.Margin = new(0, 3, 0, 0);
        hubBody!.Children.Add(reset);
    }

    private void SetHubIconHidden(HubSection section, bool hide)
    {
        if (section == HubSection.Settings) return;
        if (hide && !settings.HubDisabled.Contains(section)) settings.HubDisabled.Add(section);
        if (!hide) settings.HubDisabled.Remove(section);
        SaveHubMenu();
    }

    private void ResetHubMenu()
    {
        settings.HubOrder = Enum.GetValues<HubSection>().ToList();
        settings.HubDisabled.Clear();
        SaveHubMenu();
    }

    private void SaveHubMenu()
    {
        QueueSettingsSave();
        settingsWindow?.Refresh(settings);
        OpenHub();
    }
}
