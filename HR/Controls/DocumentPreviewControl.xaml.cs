using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using HR.Services;
using HR.Services.Files;

namespace HR.Controls
{
    public partial class DocumentPreviewControl : UserControl
    {
        private string _storedPath = string.Empty;

        public event EventHandler? ReplaceRequested;
        public event EventHandler? RemoveRequested;

        public DocumentPreviewControl()
        {
            InitializeComponent();
        }

        public string StoredPath => _storedPath;

        public void Bind(string? storedPath)
        {
            _storedPath = storedPath?.Trim() ?? string.Empty;
            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            PdfCard.Visibility = Visibility.Collapsed;

            if (_storedPath.Length == 0)
                return;

            var storage = FileStorageService.Load();
            var fullPath = storage.FullPath(_storedPath);
            if (fullPath.Length == 0 || !File.Exists(fullPath))
                return;

            if (FileContentDetector.IsPdf(fullPath) || FileContentDetector.HasPdfExtension(fullPath))
            {
                ShowPdf(storage, fullPath);
                return;
            }

            var image = ImagePicker.Load(_storedPath);
            if (image == null)
                return;

            PreviewImage.Source = image;
            PreviewImage.Visibility = Visibility.Visible;
        }

        private void ShowPdf(FileStorageService storage, string fullPath)
        {
            var name = storage.TryOriginalFileName(_storedPath) ?? Path.GetFileName(fullPath);
            PdfNameText.Text = string.IsNullOrWhiteSpace(name) ? "سند PDF" : name;
            try
            {
                PdfSizeText.Text = FileContentDetector.FormatSize(new FileInfo(fullPath).Length);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                PdfSizeText.Text = string.Empty;
            }

            PdfCard.Visibility = Visibility.Visible;
        }

        private void OpenPdf_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ImagePicker.OpenStoredDocument(_storedPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "باز کردن PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Replace_Click(object sender, RoutedEventArgs e)
            => ReplaceRequested?.Invoke(this, EventArgs.Empty);

        private void Remove_Click(object sender, RoutedEventArgs e)
            => RemoveRequested?.Invoke(this, EventArgs.Empty);
    }
}
