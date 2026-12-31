using System.Windows;

namespace HT.PrecastModel.UI.AssemblyManager
{
    public partial class PromptDialog : Window
    {
        public string Value1 => TxtValue1.Text ?? string.Empty;
        public string Value2 => TxtValue2.Text ?? string.Empty;

        public PromptDialog()
        {
            InitializeComponent();
            Loaded += (_, __) =>
            {
                TxtValue1.Focus();
                TxtValue1.SelectAll();
            };
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
            Close();
        }

        private void BtnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        public static string AskString(Window owner, string title, string prompt, string defaultValue = "")
        {
            var dlg = new PromptDialog
            {
                Owner = owner,
                Title = title
            };
            dlg.LblPrompt.Text = prompt;
            dlg.TxtValue1.Text = defaultValue ?? string.Empty;
            dlg.PanelSecondField.Visibility = Visibility.Collapsed;

            return dlg.ShowDialog() == true ? dlg.Value1 : null;
        }

        public static (bool Confirmed, string Description, string DateText) AskNewRevision(
            Window owner,
            string defaultDescription,
            string defaultDate)
        {
            var dlg = new PromptDialog
            {
                Owner = owner,
                Title = "Tạo Revision mới"
            };
            dlg.LblPrompt.Text = "Mô tả đợt Revision mới (Description):";
            dlg.TxtValue1.Text = defaultDescription ?? "FOR CONSTRUCTION";
            dlg.LblPrompt2.Text = "Ngày phát hành (Date):";
            dlg.TxtValue2.Text = defaultDate ?? string.Empty;
            dlg.PanelSecondField.Visibility = Visibility.Visible;

            bool ok = dlg.ShowDialog() == true;
            return ok
                ? (true, dlg.Value1.Trim(), dlg.Value2.Trim())
                : (false, string.Empty, string.Empty);
        }
    }
}
