using System.Windows.Controls;

namespace HR.Pages
{
    public partial class AccessDeniedPage : Page
    {
        public AccessDeniedPage(string? detail = null)
        {
            InitializeComponent();
            if (!string.IsNullOrWhiteSpace(detail))
                MessageText.Text = detail;
        }
    }
}
