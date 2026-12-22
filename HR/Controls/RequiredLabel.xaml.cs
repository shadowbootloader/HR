using System.Windows;
using System.Windows.Controls;

namespace HR.Controls
{
    public partial class RequiredLabel : UserControl
    {
        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register(nameof(Text), typeof(string), typeof(RequiredLabel),
                new PropertyMetadata(string.Empty, OnTextChanged));

        public RequiredLabel()
        {
            InitializeComponent();
            CaptionRun.Text = Text ?? string.Empty;
        }

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is RequiredLabel label && label.CaptionRun != null)
                label.CaptionRun.Text = e.NewValue as string ?? string.Empty;
        }
    }
}
