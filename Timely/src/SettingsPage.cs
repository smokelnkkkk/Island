using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Timely
{
    internal sealed class SettingsPage : UserControl, IDisposable
    {
        private readonly SharedProfile shared;
        private readonly ContentControl tabs = new ContentControl();
        private readonly Grid layers = new Grid();
        private readonly DockPanel root = new DockPanel { Margin = new Thickness(24, 19, 20, 15) };
        private readonly PageTransition sections = new PageTransition(60);
        private readonly Button back;
        private ScrollViewer scroll;
        private readonly TextBlock message = TimelyUi.Label("Сохранено", 13, TimelyUi.Muted);
        private readonly DispatcherTimer applySchedule = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly DispatcherTimer applyTint = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly DispatcherTimer applyNotice = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private readonly DispatcherTimer applyGlass = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly DispatcherTimer previewTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly GlassControls ui;
        private Border confirmation;
        private bool active;
        private StackPanel groupSection;
        private string groupKey;
        private string tintInput;
        private string leadInput;
        private TextBox addedLessonInput;
        private int category;
        private int day;
        private bool bellEditor;
        private Schedule draft;
        private Dictionary<string, int> groups;
        private GlassSettings appearance;
        private Action<GlassSettings> pending;
        private Border previewHost;
        private GlassView preview;
        private string previewKey;
        private int previewSize = 1;
        private bool writing;

        public SettingsPage(SharedProfile shared, Action goBack, Func<FrameworkElement> windowActions)
        {
            this.shared = shared;
            ui = new GlassControls(shared.Current.Glass);
            appearance = Copy(shared.Current.Glass);
            ResetScheduleDraft();

            Content = layers;
            layers.Children.Add(root);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14), Background = Brushes.Transparent };
            back = ui.Button("←  Назад", goBack);
            back.Margin = new Thickness(0, 0, 12, 0);
            AutomationProperties.SetName(back, "Назад");
            DockPanel.SetDock(back, Dock.Left);
            header.Children.Add(back);
            var controls = windowActions();
            controls.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(controls, Dock.Right);
            header.Children.Add(controls);
            message.MaxWidth = 185;
            DockPanel.SetDock(message, Dock.Right);
            header.Children.Add(message);
            var heading = TimelyUi.Label("Настройки", 25, null, true);
            header.Children.Add(heading);
            heading.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                var owner = Window.GetWindow(this);
                if (owner != null && e.ButtonState == MouseButtonState.Pressed)
                    owner.DragMove();
            };
            DockPanel.SetDock(header, Dock.Top);
            root.Children.Add(header);
            tabs.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(tabs, Dock.Top);
            root.Children.Add(tabs);
            root.Children.Add(sections);
            applySchedule.Tick += delegate { SaveSchedule(); };
            applyTint.Tick += delegate { SaveTint(); };
            applyNotice.Tick += delegate { SaveNoticeLead(); };
            applyGlass.Tick += delegate { FlushGlass(); };
            previewTick.Tick += delegate { DrawPreview(false); };
            shared.Changed += OnProfile;
            PreviewKeyDown += delegate(object sender, KeyEventArgs key)
            {
                if (key.Key == Key.Escape)
                {
                    if (confirmation != null)
                        CloseConfirmation();
                    else
                        goBack();
                    key.Handled = true;
                }
            };
            Build(true);
        }

        public void SetActive(bool value)
        {
            active = value;
            if (value)
            {
                if (previewHost != null)
                {
                    DrawPreview(false);
                    previewTick.Start();
                }
                Dispatcher.BeginInvoke(new Action(delegate { if (active && back.IsLoaded) back.Focus(); }), DispatcherPriority.Loaded);
            }
            else
            {
                CloseConfirmation();
                previewTick.Stop();
            }
        }

        public void Dispose()
        {
            shared.Changed -= OnProfile;
            SetActive(false);
            if (applySchedule.IsEnabled)
                SaveSchedule();
            if (applyTint.IsEnabled)
                SaveTint();
            if (applyNotice.IsEnabled)
                SaveNoticeLead();
            FlushGlass();
        }

        private void Build(bool resetScroll, int direction = 0)
        {
            double offset = scroll == null ? 0 : scroll.VerticalOffset;
            tabs.Content = Segments(new[] { "Расписание", "Оформление", "Уведомления" }, category, index =>
            {
                if (index == category)
                    return;
                int step = index > category ? 1 : -1;
                category = index;
                Build(true, step);
            });
            previewHost = null;
            preview = null;
            groupSection = null;
            groupKey = null;
            previewTick.Stop();
            if (scroll == null || direction != 0)
            {
                scroll = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                };
                GlassControls.SetScrollbars(scroll);
            }
            if (category == 0) scroll.Content = SchedulePage();
            else if (category == 1) scroll.Content = AppearancePage();
            else scroll.Content = NoticePage();
            sections.Show(scroll, direction, direction != 0 && ui.Animate && IsLoaded);
            if (resetScroll)
                scroll.ScrollToTop();
            else
                scroll.ScrollToVerticalOffset(offset);
        }

        private void ResetScheduleDraft()
        {
            var current = shared.Current;
            draft = CopySchedule(current.Schedule);
            groups = new Dictionary<string, int>(current.Groups);
        }

        private static Schedule CopySchedule(Schedule sourceSchedule)
        {
            return new Schedule
            {
                Bells = sourceSchedule.Bells.Select(bell => new Bell { Start = bell.Start, End = bell.End }).ToArray(),
                Days = Enumerable.Range(1, 5).Select(weekday =>
                {
                    var source = sourceSchedule.Days.FirstOrDefault(entry => entry.Weekday == weekday);
                    return new SchoolDay
                    {
                        Weekday = weekday,
                        Lessons = source == null ? new LessonEntry[0] : source.Lessons.Select(item => new LessonEntry
                        {
                            Slot = item.Slot, Subject = item.Subject.Trim(), Room = (item.Room ?? "").Trim(), Cancelled = item.Cancelled
                        }).ToArray()
                    };
                }).ToArray()
            };
        }

        private FrameworkElement SchedulePage()
        {
            var panel = Page();
            panel.Children.Add(Segments(new[] { "Уроки и группы", "Звонки" }, bellEditor ? 1 : 0, index =>
            {
                if (bellEditor == (index == 1))
                    return;
                bellEditor = index == 1;
                Build(true, bellEditor ? 1 : -1);
            }));
            if (bellEditor)
                EditBells(panel);
            else
                EditLessons(panel);

            var reset = ui.Button("Восстановить исходное расписание", () => ConfirmScheduleReset(delegate
            {
                applySchedule.Stop();
                if (shared.Update(profile => { profile.Schedule = Schedule.LoadDefault(); profile.Groups.Clear(); }))
                {
                    ResetScheduleDraft();
                    Status("Исходное расписание восстановлено.");
                    Build(false);
                }
                else ShowWriteError();
            }));
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(reset);
            return panel;
        }

        private void EditLessons(Panel panel)
        {
            panel.Children.Add(Heading("Редактор уроков"));
            var days = Segments(new[] { "Пн", "Вт", "Ср", "Чт", "Пт" }, day, index =>
            {
                if (day == index)
                    return;
                day = index;
                Build(false);
            }, TimelyUi.Days);
            panel.Children.Add(days);

            var selected = draft.Days[day];
            addedLessonInput = null;
            foreach (var lesson in selected.Lessons.OrderBy(item => item.Slot))
                panel.Children.Add(LessonCard(selected, lesson));
            int free = Enumerable.Range(1, draft.Bells.Length).Except(selected.Lessons.Select(lesson => lesson.Slot)).FirstOrDefault();
            var add = ui.Button("+  Добавить урок", delegate
            {
                selected.Lessons = selected.Lessons.Concat(new[] { new LessonEntry { Slot = free, Subject = "" } }).ToArray();
                Build(false);
                if (addedLessonInput != null)
                {
                    addedLessonInput.BringIntoView();
                    addedLessonInput.Focus();
                }
            });
            add.IsEnabled = free != 0;
            add.ToolTip = free == 0 ? "Все звонки заняты. Добавьте звонок на соседней вкладке." : null;
            ToolTipService.SetShowOnDisabled(add, true);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 5, 0, 0);
            panel.Children.Add(add);
            panel.Children.Add(Heading("Группы по предметам"));
            groupSection = new StackPanel();
            panel.Children.Add(groupSection);
            UpdateGroups();
        }

        private FrameworkElement LessonCard(SchoolDay selected, LessonEntry lesson)
        {
            var content = new StackPanel();
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var delete = ui.Button("", delegate
            {
                selected.Lessons = selected.Lessons.Where(item => item != lesson).ToArray();
                CommitScheduleEdit();
                Build(false);
            });
            delete.Content = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M2 4H14 M6 4V2H10V4 M4 4L5 14H11L12 4 M7 7V11 M9 7V11"),
                Stroke = ui.Accent, StrokeThickness = 1.25, StrokeLineJoin = PenLineJoin.Round
            };
            delete.Padding = new Thickness(9, 7, 9, 7);
            delete.VerticalAlignment = VerticalAlignment.Top;
            delete.ToolTip = "Удалить урок";
            AutomationProperties.SetName(delete, "Удалить урок");
            DockPanel.SetDock(delete, Dock.Right);
            header.Children.Add(delete);
            var icon = ui.Card(SubjectIcons.Create(lesson.Subject ?? "", 21, ui.Accent), 0);
            icon.Width = icon.Height = 41;
            icon.CornerRadius = new CornerRadius(12);
            icon.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var available = Enumerable.Range(1, draft.Bells.Length)
                .Where(number => number == lesson.Slot || !selected.Lessons.Any(item => item.Slot == number))
                .Select(number => number + "-й урок").ToArray();
            var slot = ui.Dropdown(available, lesson.Slot + "-й урок", "Номер урока");
            slot.Width = 108;
            slot.HorizontalAlignment = HorizontalAlignment.Left;
            slot.SelectionChanged += delegate
            {
                var name = slot.SelectedItem as string;
                if (name == null)
                    return;
                lesson.Slot = int.Parse(name.Substring(0, name.IndexOf('-')), CultureInfo.InvariantCulture);
                CommitScheduleEdit();
                Dispatcher.BeginInvoke(new Action(delegate { Build(false); }));
            };
            info.Children.Add(slot);
            var bell = draft.Bells[lesson.Slot - 1];
            info.Children.Add(TimelyUi.Label(bell.Start + "–" + bell.End, 12, TimelyUi.Muted));
            header.Children.Add(info);
            content.Children.Add(header);
            var fields = Columns(0, 150);
            var subject = ui.Input(lesson.Subject, "Предмет", value =>
            {
                lesson.Subject = value;
                icon.Child = SubjectIcons.Create(value.Trim(), 21, ui.Accent);
                QueueScheduleSave();
            });
            if (string.IsNullOrWhiteSpace(lesson.Subject))
                addedLessonInput = subject;
            Cell(fields, Field("Предмет", subject), 0);
            Cell(fields, Field("Кабинет", ui.Input(lesson.Room, "Кабинет", value =>
            {
                lesson.Room = value;
                QueueScheduleSave();
            })), 1);
            content.Children.Add(fields);
            content.Children.Add(SwitchRow("Урок отменён", lesson.Cancelled, value =>
            {
                lesson.Cancelled = value;
                CommitScheduleEdit();
            }));
            var card = ui.Card(content);
            card.Margin = new Thickness(0, 0, 0, 9);
            return card;
        }

        private void UpdateGroups()
        {
            if (groupSection == null)
                return;
            var subjects = draft.Days.SelectMany(entry => entry.Lessons)
                .Where(item => !string.IsNullOrWhiteSpace(item.Subject) && RoomPair(item.Room) != null)
                .GroupBy(item => item.Subject.Trim()).OrderBy(group => group.Key).ToArray();
            string key = string.Join("\n", subjects.Select(group => group.Key + "|" + string.Join("|", group.Select(item => item.Room))));
            if (groupKey == key)
                return;
            groupKey = key;
            groupSection.Children.Clear();
            if (subjects.Length == 0)
                groupSection.Children.Add(ui.Card(TimelyUi.Label("Укажите два кабинета через /, чтобы появился выбор группы.", 13, TimelyUi.Muted)));
            foreach (var subjectLessons in subjects)
            {
                string subject = subjectLessons.Key;
                int group;
                groups.TryGetValue(subject, out group);
                var entry = new StackPanel();
                var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var icon = SubjectIcons.Create(subject, 16, ui.Accent);
                icon.Margin = new Thickness(0, 0, 8, 0);
                header.Children.Add(icon);
                header.Children.Add(TimelyUi.Label(subject, 15, null, true));
                entry.Children.Add(header);
                var choices = new UniformGrid { Rows = 1 };
                var buttons = new Button[3];
                for (int i = 0; i < buttons.Length; i++)
                {
                    int choice = i;
                    string label = i == 0 ? "Оба кабинета" : "Группа " + i;
                    var button = ui.Button(label, delegate
                    {
                        if (!shared.Update(profile =>
                        {
                            if (choice == 0) profile.Groups.Remove(subject);
                            else profile.Groups[subject] = choice;
                        }))
                        {
                            ShowWriteError();
                            return;
                        }
                        if (choice == 0) groups.Remove(subject);
                        else groups[subject] = choice;
                        for (int index = 0; index < buttons.Length; index++)
                            ui.Mark(buttons[index], index == choice);
                        Saved();
                    }, i == group);
                    if (i > 0)
                    {
                        string rooms = string.Join(" / ", subjectLessons.Select(item => RoomPair(item.Room)[choice - 1]).Distinct());
                        button.Content = new TextBlock { Text = label + "\nКаб. " + rooms, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
                    }
                    AutomationProperties.SetName(button, label + " · " + subject);
                    button.Margin = new Thickness(i == 0 ? 0 : 5, 0, 0, 0);
                    choices.Children.Add(buttons[i] = button);
                }
                entry.Children.Add(choices);
                var card = ui.Card(entry);
                card.Margin = new Thickness(0, 0, 0, 7);
                groupSection.Children.Add(card);
            }
        }

        private static string[] RoomPair(string room)
        {
            var values = (room ?? "").Split('/').Select(value => value.Trim()).ToArray();
            return values.Length == 2 && values.All(value => value.Length > 0) ? values : null;
        }

        private void EditBells(Panel panel)
        {
            panel.Children.Add(Heading("Расписание звонков"));
            for (int i = 0; i < draft.Bells.Length; i++)
            {
                var bell = draft.Bells[i];
                var row = Columns(104, 0, 0);
                Cell(row, TimelyUi.Label((i + 1) + "-й урок", 14, null, true), 0);
                Cell(row, Field("Начало", ui.Input(bell.Start, "Начало урока " + (i + 1),
                    value => { bell.Start = value; QueueScheduleSave(); }, 5)), 1);
                Cell(row, Field("Окончание", ui.Input(bell.End, "Окончание урока " + (i + 1),
                    value => { bell.End = value; QueueScheduleSave(); }, 5)), 2);
                var card = ui.Card(row, 10);
                card.Margin = new Thickness(0, 0, 0, 7);
                panel.Children.Add(card);
            }
            var actions = new WrapPanel();
            panel.Children.Add(actions);
            AddButton(actions, "Добавить звонок", delegate
            {
                TimeSpan time;
                var last = draft.Bells.LastOrDefault();
                if (last == null)
                    time = TimeSpan.FromHours(8);
                else if (ScheduleValidation.Time(last.End, out time))
                    time = time.Add(TimeSpan.FromMinutes(10));
                else
                {
                    Status("Проверьте время окончания последнего звонка.", true);
                    return;
                }
                if (time.Add(TimeSpan.FromMinutes(40)) >= TimeSpan.FromDays(1))
                {
                    Status("До конца суток не осталось места для ещё одного урока.", true);
                    return;
                }
                draft.Bells = draft.Bells.Concat(new[] { new Bell
                {
                    Start = time.ToString(@"hh\:mm"),
                    End = time.Add(TimeSpan.FromMinutes(40)).ToString(@"hh\:mm")
                } }).ToArray();
                CommitScheduleEdit();
                Build(false);
            });
            var remove = AddButton(actions, "Удалить последний звонок", delegate
            {
                if (draft.Days.SelectMany(entry => entry.Lessons).Any(lesson => lesson.Slot == draft.Bells.Length))
                {
                    Status("Сначала удалите уроки, назначенные на этот звонок.", true);
                    return;
                }
                draft.Bells = draft.Bells.Take(draft.Bells.Length - 1).ToArray();
                CommitScheduleEdit();
                Build(false);
            });
            remove.IsEnabled = draft.Bells.Length > 0;
        }

        private void QueueScheduleSave()
        {
            Queue(applySchedule);
        }

        private void CommitScheduleEdit()
        {
            if (!applySchedule.IsEnabled)
                SaveSchedule();
        }

        private void SaveSchedule()
        {
            applySchedule.Stop();
            string error;
            if (!ScheduleValidation.Valid(draft, out error))
            {
                if (category == 0)
                    Status(error, true);
                return;
            }
            if (draft.Days.SelectMany(entry => entry.Lessons).Any(lesson =>
                !string.IsNullOrWhiteSpace(lesson.Room) && lesson.Room.Contains("/") &&
                lesson.Room.Split('/').Any(string.IsNullOrWhiteSpace)))
            {
                if (category == 0)
                    Status("Укажите кабинет по обе стороны от «/».", true);
                return;
            }
            var schedule = CopySchedule(draft);
            if (!shared.Update(profile => profile.Schedule = schedule))
            {
                ShowWriteError();
                return;
            }
            if (category == 0)
            {
                Saved();
                UpdateGroups();
            }
        }

        private FrameworkElement AppearancePage()
        {
            var panel = Page();
            panel.Children.Add(Heading("Стекло"));
            var appearanceCard = new StackPanel();
            appearanceCard.Children.Add(Segments(new[] { "Clear Glass", "Tinted Glass" }, appearance.Clear ? 0 : 1, index =>
            {
                bool clear = index == 0;
                if (clear == appearance.Clear)
                    return;
                Color parsed;
                if (tintInput != null && !GlassView.TryTint(tintInput, out parsed))
                {
                    applyTint.Stop();
                    tintInput = null;
                    appearance.Tint = shared.Current.Glass.Tint;
                }
                ChangeGlass(item => item.Clear = clear);
                FlushGlass();
                Build(false);
            }));

            var colors = new WrapPanel { Margin = new Thickness(0, 3, 0, 7) };
            var custom = ui.Input(tintInput ?? appearance.Tint, "Цвет стекла в формате #RRGGBB", value =>
            {
                tintInput = value;
                Color parsed;
                if (GlassView.TryTint(value, out parsed))
                    ShowDraftTint(value);
                Queue(applyTint);
            }, 7);
            custom.Width = 105;
            custom.Margin = new Thickness(0, 0, 9, 0);
            colors.Children.Add(custom);
            string[] hex = { "#D58B50", "#668EC8", "#72A985", "#B788BC", "#DA8278" };
            string[] names = { "Янтарный", "Синий", "Зелёный", "Сиреневый", "Розовый" };
            for (int i = 0; i < hex.Length; i++)
            {
                string color = hex[i];
                var swatch = AddButton(colors, "", () => custom.Text = color);
                swatch.Width = 33;
                swatch.Height = 33;
                swatch.Background = TimelyUi.Brush(color);
                swatch.ToolTip = names[i];
                AutomationProperties.SetName(swatch, names[i]);
            }
            appearanceCard.Children.Add(Field("Цвет стекла", colors));
            AddSlider(appearanceCard, "Прозрачность", 1 - appearance.Opacity, value => ChangeGlass(item => item.Opacity = 1 - value));
            AddSlider(appearanceCard, "Размытие (имитация)", appearance.Blur, value => ChangeGlass(item => item.Blur = value));
            AddSlider(appearanceCard, "Блики", appearance.Highlights, value => ChangeGlass(item => item.Highlights = value));
            appearanceCard.Children.Add(SwitchRow("Анимации", appearance.Animate, value => ChangeGlass(item => item.Animate = value)));
            panel.Children.Add(ui.Card(appearanceCard));
            var reset = ui.Button("Сбросить оформление", delegate
            {
                pending = null;
                tintInput = null;
                applyTint.Stop();
                applyGlass.Stop();
                if (shared.Update(profile => profile.Glass = new GlassSettings()))
                {
                    appearance = Copy(shared.Current.Glass);
                    ui.Apply(appearance);
                    Saved();
                    Build(false);
                }
                else ShowWriteError();
            });
            reset.HorizontalAlignment = HorizontalAlignment.Left;
            reset.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(reset);
            panel.Children.Add(Heading("Предпросмотр виджета"));
            string[] labels = { "Компактный", "Средний", "Большой" };
            panel.Children.Add(Segments(labels, previewSize, index =>
            {
                if (previewSize == index)
                    return;
                previewSize = index;
                Build(false);
            }));
            previewHost = ui.Card(null, 0);
            previewHost.Background = ui.Base;
            previewHost.SizeChanged += delegate { DrawPreview(true); };
            panel.Children.Add(previewHost);
            DrawPreview(true);
            if (active)
                previewTick.Start();
            return panel;
        }

        private void ChangeGlass(Action<GlassSettings> change)
        {
            change(appearance);
            pending += change;
            if (!applyGlass.IsEnabled)
                applyGlass.Start();
            ui.Apply(appearance);
            DrawPreview(true);
        }

        private void ShowDraftTint(string value)
        {
            appearance.Tint = value.ToUpperInvariant();
            ui.Apply(appearance);
            DrawPreview(true);
        }

        private void SaveTint()
        {
            applyTint.Stop();
            Color parsed;
            if (!GlassView.TryTint(tintInput, out parsed))
            {
                ShowDraftTint(shared.Current.Glass.Tint);
                if (category == 1)
                    Status("Введите цвет в формате #RRGGBB.", true);
                return;
            }
            string value = tintInput.ToUpperInvariant();
            tintInput = null;
            ChangeGlass(item => item.Tint = value);
            FlushGlass();
        }

        private void FlushGlass()
        {
            applyGlass.Stop();
            var changes = pending;
            pending = null;
            if (changes == null)
                return;
            writing = true;
            bool success = shared.Update(profile => changes(profile.Glass));
            writing = false;
            if (success)
                Saved();
            else
                ShowWriteError();
        }

        private void DrawPreview(bool force)
        {
            if (previewHost == null)
                return;
            var snapshot = shared.Current.Preview;
            DateTime now = snapshot != null && snapshot.IsActive() ? snapshot.Now : DateTime.Now;
            var state = shared.Current.Engine().At(now);
            double maxWidth = previewHost.ActualWidth > 0 ? Math.Max(0, previewHost.ActualWidth - 2) : 720;
            var size = new[] { new Size(320, 220), new Size(612, 272), new Size(680, 455) }[previewSize];
            double width = Math.Min(size.Width, maxWidth);
            string key = shared.Current.Revision + "|" + now.Date + "|" + state.Phase + "|" +
                (state.Main == null ? "" : state.Main.Start.ToString("o")) + "|" + width;
            if (force || previewKey != key)
            {
                preview = new GlassView(state, now, GlassView.LayoutFor(width, size.Height), appearance)
                {
                    Width = width, Height = size.Height
                };
                previewHost.Child = preview;
                previewKey = key;
            }
            else if (preview != null)
                preview.SetProgress(state.ProgressAt(now), true);
        }

        private FrameworkElement NoticePage()
        {
            var panel = Page();
            bool enabled = shared.Current.Notifications;
            panel.Children.Add(Heading("Напоминания об уроках"));
            panel.Children.Add(ui.Card(SwitchRow("Напоминать о начале урока", enabled, value =>
            {
                if (!shared.Update(profile => profile.Notifications = value))
                    ShowWriteError();
                else Saved();
            })));
            var timing = new StackPanel();
            var minutes = ui.Input(leadInput ?? shared.Current.LeadMinutes.ToString(), "Минут до урока", value =>
            {
                leadInput = value;
                Queue(applyNotice);
            }, 3);
            minutes.Width = 96;
            minutes.HorizontalAlignment = HorizontalAlignment.Left;
            timing.Children.Add(Field("За сколько минут предупредить", minutes));
            var hint = TimelyUi.Label("От 1 до 120 минут", 12, TimelyUi.Muted);
            hint.Margin = new Thickness(0, 6, 0, 0);
            timing.Children.Add(hint);
            var card = ui.Card(timing);
            card.Margin = new Thickness(0, 9, 0, 0);
            panel.Children.Add(card);
            var test = ui.Button("Отправить тестовое уведомление", SendTestNotice);
            test.HorizontalAlignment = HorizontalAlignment.Left;
            test.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(test);
            return panel;
        }

        private void SendTestNotice()
        {
            var profile = shared.Current;
            var preview = profile.Preview;
            DateTime now = preview != null && preview.IsActive() ? preview.Now : DateTime.Now;
            var lesson = profile.Engine().At(now).Main ?? new ScheduleEngine(Schedule.LoadDefault()).At(now).Main;
            if (WindowsTestToast.Show(lesson))
                Status("Тестовое уведомление отправлено.");
            else
                Status("Windows не приняла тестовое уведомление.", true);
        }

        private void SaveNoticeLead()
        {
            applyNotice.Stop();
            int value;
            if (!int.TryParse(leadInput, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value < 1 || value > 120)
            {
                if (category == 2)
                    Status("Введите от 1 до 120 минут.", true);
                return;
            }
            if (shared.Update(profile => profile.LeadMinutes = value))
            {
                leadInput = null;
                Saved();
            }
            else ShowWriteError();
        }

        private void OnProfile()
        {
            if (pending == null && !writing)
            {
                var saved = shared.Current.Glass;
                if (appearance.Clear != saved.Clear || (tintInput == null && appearance.Tint != saved.Tint) ||
                    appearance.Opacity != saved.Opacity || appearance.Blur != saved.Blur ||
                    appearance.Highlights != saved.Highlights || appearance.Animate != saved.Animate)
                {
                    appearance = Copy(saved);
                    ui.Apply(appearance);
                    if (category == 1) Build(false);
                }
            }
            DrawPreview(false);
        }

        private static GlassSettings Copy(GlassSettings value)
        {
            return new GlassSettings
            {
                Clear = value.Clear, Tint = value.Tint, Opacity = value.Opacity,
                Blur = value.Blur, Highlights = value.Highlights, Animate = value.Animate
            };
        }

        private void ConfirmScheduleReset(Action restoreSchedule)
        {
            if (confirmation != null)
                return;
            var body = new StackPanel();
            body.Children.Add(TimelyUi.Label("Восстановить расписание?", 20, null, true));
            var explanation = TimelyUi.Label("Ваши правки уроков, звонков и групп будут сброшены.", 14, TimelyUi.Muted);
            explanation.Margin = new Thickness(0, 7, 0, 15);
            body.Children.Add(explanation);
            var buttons = new UniformGrid { Rows = 1 };
            var cancel = ui.Button("Отмена", CloseConfirmation);
            buttons.Children.Add(cancel);
            var restore = ui.Button("Восстановить", delegate
            {
                CloseConfirmation();
                restoreSchedule();
            }, true);
            restore.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(restore);
            body.Children.Add(buttons);
            var card = ui.Card(body, 19);
            card.Width = 380;
            card.Background = ui.Popup;
            card.HorizontalAlignment = HorizontalAlignment.Center;
            card.VerticalAlignment = VerticalAlignment.Center;
            confirmation = new Border { Background = TimelyUi.Brush("#870D0B0B"), Child = card };
            KeyboardNavigation.SetTabNavigation(confirmation, KeyboardNavigationMode.Cycle);
            root.IsEnabled = false;
            layers.Children.Add(confirmation);
            cancel.Focus();
        }

        private void CloseConfirmation()
        {
            if (confirmation == null)
                return;
            layers.Children.Remove(confirmation);
            confirmation = null;
            root.IsEnabled = true;
            back.Focus();
        }

        private void Status(string text, bool invalid = false)
        {
            message.Text = text;
            message.Foreground = invalid ? TimelyUi.Brush("#FFFFBAA6") : TimelyUi.Muted;
        }

        private void Saved()
        {
            Color parsed;
            int lead;
            if (category == 1 && tintInput != null && !GlassView.TryTint(tintInput, out parsed))
                Status("Введите цвет в формате #RRGGBB.", true);
            else if (category == 2 && leadInput != null &&
                (!int.TryParse(leadInput, NumberStyles.None, CultureInfo.InvariantCulture, out lead) || lead < 1 || lead > 120))
                Status("Введите от 1 до 120 минут.", true);
            else
                Status("Сохранено");
        }
        private void ShowWriteError() { Status("Не удалось записать настройки. Попробуйте ещё раз.", true); }

        private void Queue(DispatcherTimer timer)
        {
            timer.Stop();
            timer.Start();
            Status("Сохранение…");
        }

        private FrameworkElement Segments(string[] labels, int active, Action<int> select, string[] tooltips = null)
        {
            var row = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, 0, 8) };
            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var button = ui.Button(labels[i], () => select(index), active == i);
                button.Margin = new Thickness(i == 0 ? 0 : 6, 0, 0, 0);
                if (tooltips != null)
                {
                    button.ToolTip = tooltips[i];
                    AutomationProperties.SetName(button, tooltips[i]);
                }
                row.Children.Add(button);
            }
            return row;
        }

        private Button AddButton(Panel panel, string title, Action click, bool selected = false)
        {
            var button = ui.Button(title, click, selected);
            button.Margin = new Thickness(0, 0, 7, 5);
            panel.Children.Add(button);
            return button;
        }

        private static StackPanel Page() { return new StackPanel { Margin = new Thickness(0, 0, 9, 6) }; }

        private static FrameworkElement Heading(string caption)
        {
            var text = TimelyUi.Label(caption, 16, null, true);
            text.Margin = new Thickness(0, 13, 0, 6);
            return text;
        }

        private static Grid Columns(params double[] widths)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            foreach (double width in widths)
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0
                    ? new GridLength(1, GridUnitType.Star) : new GridLength(width) });
            return row;
        }

        private static void Cell(Grid row, FrameworkElement control, int column)
        {
            control.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(control, column);
            row.Children.Add(control);
        }

        private static FrameworkElement Field(string label, FrameworkElement control)
        {
            var field = new StackPanel();
            var caption = TimelyUi.Label(label, 12, TimelyUi.Muted);
            caption.Margin = new Thickness(1, 0, 0, 4);
            field.Children.Add(caption);
            field.Children.Add(control);
            return field;
        }

        private FrameworkElement SwitchRow(string label, bool enabled, Action<bool> change)
        {
            var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
            var toggle = ui.Switch(label, enabled, change);
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            row.Children.Add(TimelyUi.Label(label, 13));
            return row;
        }

        private void AddSlider(Panel parent, string label, double value, Action<double> change)
        {
            var row = Columns(146, 0);
            Cell(row, TimelyUi.Label(label, 13), 0);
            Cell(row, ui.Slider(label, value, change), 1);
            parent.Children.Add(row);
        }
    }
}
