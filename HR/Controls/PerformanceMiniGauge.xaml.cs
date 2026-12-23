using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HR.Controls
{
    public partial class PerformanceMiniGauge : UserControl
    {
        public PerformanceMiniGauge()
        {
            InitializeComponent();
            UpdateGauge();
        }

        public static readonly DependencyProperty ValueProperty =
            DependencyProperty.Register(
                nameof(Value),
                typeof(double),
                typeof(PerformanceMiniGauge),
                new PropertyMetadata(0.0, OnValueChanged));

        public double Value
        {
            get => (double)GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public static readonly DependencyProperty LabelProperty =
            DependencyProperty.Register(
                nameof(Label),
                typeof(string),
                typeof(PerformanceMiniGauge),
                new PropertyMetadata(""));

        public string Label
        {
            get => (string)GetValue(LabelProperty);
            set => SetValue(LabelProperty, value);
        }

        public static readonly DependencyProperty FixedFillProperty =
            DependencyProperty.Register(nameof(FixedFill), typeof(string), typeof(PerformanceMiniGauge),
                new PropertyMetadata(null, OnValueChanged));

        public string? FixedFill
        {
            get => (string?)GetValue(FixedFillProperty);
            set => SetValue(FixedFillProperty, value);
        }

        private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is PerformanceMiniGauge gauge)
                gauge.UpdateGauge();
        }

        private void UpdateGauge()
        {
            if (GaugeBar == null)
                return;

            string fill;
            if (!string.IsNullOrWhiteSpace(FixedFill))
                fill = FixedFill;
            else if (Value >= 90)
                fill = "#22C55E";
            else if (Value >= 80)
                fill = "#3B82F6";
            else if (Value >= 70)
                fill = "#F59E0B";
            else
                fill = "#EF4444";

            GaugeBar.Foreground = (Brush)new BrushConverter().ConvertFromString(fill)!;
        }
    }
}
