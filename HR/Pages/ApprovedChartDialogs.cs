using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HR.Controls;
using HR.Services.Org;

namespace HR.Pages
{
    internal static class ApprovedChartDialogs
    {
        public static ApprovedChartDeleteMode? AskDeleteMode(Window? owner, string seatTitle)
        {
            var window = BaseWindow(owner, "حذف جایگاه", 480, 250);
            ApprovedChartDeleteMode? choice = null;
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                Text = "جایگاه «" + seatTitle + "» زیرمجموعه دارد. تکلیف زیرمجموعه‌ها چیست؟",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.White,
                Margin = new Thickness(0, 0, 0, 16)
            });
            var reparent = ActionButton("انتقال زیرمجموعه‌ها به بالادستی این جایگاه", "#0F766E");
            var subtree = ActionButton("حذف کل زیرشاخه", "#7F1D1D");
            var cancel = ActionButton("انصراف", "#1E293B");
            reparent.Click += (_, _) => { choice = ApprovedChartDeleteMode.ReparentChildren; window.DialogResult = true; };
            subtree.Click += (_, _) => { choice = ApprovedChartDeleteMode.DeleteSubtree; window.DialogResult = true; };
            cancel.Click += (_, _) => { window.DialogResult = false; };
            panel.Children.Add(reparent);
            panel.Children.Add(subtree);
            panel.Children.Add(cancel);
            window.Content = panel;
            return window.ShowDialog() == true ? choice : null;
        }

        public static bool Confirm(Window? owner, string title, string message)
        {
            var answer = MessageBox.Show(owner ?? Application.Current?.MainWindow, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning);
            return answer == MessageBoxResult.Yes;
        }

        public static bool TryAskApprove(Window? owner, out string? note)
        {
            var window = BaseWindow(owner, "تصویب چارت", 460, 250);
            string? captured = null;
            var accepted = false;
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new TextBlock
            {
                Text = "این پیش‌نویس تصویب شود؟ پس از تصویب نسخه فقط خواندنی است.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.White,
                Margin = new Thickness(0, 0, 0, 8)
            });
            panel.Children.Add(new TextBlock
            {
                Text = "یادداشت تصویب (اختیاری)",
                Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                Margin = new Thickness(0, 0, 0, 4)
            });
            var box = new TextBox
            {
                Height = 64,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55))
            };
            panel.Children.Add(box);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            var ok = ActionButton("تصویب", "#0F766E");
            var cancel = ActionButton("انصراف", "#1E293B");
            ok.Click += (_, _) => { captured = box.Text; accepted = true; window.DialogResult = true; };
            cancel.Click += (_, _) => { window.DialogResult = false; };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            window.Content = panel;
            var shown = window.ShowDialog() == true && accepted;
            note = shown ? captured : null;
            return shown;
        }

        public static (string Title, Guid? JobProfileId, string? JobProfileTitle, string? Description)? AskSeat(
            Window? owner,
            string caption,
            IReadOnlyList<(Guid Id, string Title)> profiles)
        {
            var window = BaseWindow(owner, caption, 480, 330);
            (string, Guid?, string?, string?)? result = null;
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(new RequiredLabel { Text = "عنوان جایگاه", Margin = new Thickness(0, 0, 0, 4) });
            var title = Field();
            panel.Children.Add(title);
            panel.Children.Add(new TextBlock { Text = "شناسنامه شغل", Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 4) });
            var profile = new ComboBox { Height = 34, Margin = new Thickness(0, 0, 0, 8) };
            var items = new List<ProfilePick> { new(Guid.Empty, "— بدون شناسنامه شغل —") };
            items.AddRange(profiles.Select(item => new ProfilePick(item.Id, item.Title)));
            profile.ItemsSource = items;
            profile.DisplayMemberPath = nameof(ProfilePick.Title);
            profile.SelectedValuePath = nameof(ProfilePick.Id);
            profile.SelectedIndex = 0;
            panel.Children.Add(profile);
            panel.Children.Add(new TextBlock { Text = "شرح", Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 4) });
            var description = Field();
            description.Height = 64;
            description.AcceptsReturn = true;
            description.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(description);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            var ok = ActionButton("ثبت", "#2563EB");
            var cancel = ActionButton("انصراف", "#1E293B");
            ok.Click += (_, _) =>
            {
                var selected = profile.SelectedItem as ProfilePick;
                Guid? id = selected == null || selected.Id == Guid.Empty ? null : selected.Id;
                result = (title.Text, id, id == null ? null : selected!.Title, description.Text);
                window.DialogResult = true;
            };
            cancel.Click += (_, _) => window.DialogResult = false;
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            window.Content = panel;
            return window.ShowDialog() == true ? result : null;
        }

        private static Window BaseWindow(Window? owner, string title, double width, double height) => new()
        {
            Title = title,
            Width = width,
            Height = height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner ?? Application.Current?.MainWindow,
            Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x11, 0x20)),
            FlowDirection = FlowDirection.RightToLeft,
            FontFamily = new FontFamily("pack://application:,,,/Fonts/#B Nazanin"),
            ResizeMode = ResizeMode.NoResize
        };

        private static Button ActionButton(string text, string background) => new()
        {
            Content = text,
            Height = 34,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(12, 0, 12, 0),
            Background = (Brush)new BrushConverter().ConvertFromString(background)!,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0)
        };

        private static TextBox Field() => new()
        {
            Height = 34,
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
            Foreground = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x33, 0x41, 0x55)),
            Padding = new Thickness(8, 4, 8, 4)
        };

        private sealed class ProfilePick
        {
            public ProfilePick(Guid id, string title)
            {
                Id = id;
                Title = title;
            }

            public Guid Id { get; }
            public string Title { get; }
        }
    }
}
