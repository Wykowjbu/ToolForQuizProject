using System.Windows;
using System.Windows.Controls;
using ToolForQuizProject.Tools.OcrTool;
using ToolForQuizProject.Tools.TextToJsonTool;

namespace ToolForQuizProject
{
    public partial class MainWindow : Window
    {
        // Cache các tool view để không tạo lại mỗi lần click
        private readonly Dictionary<string, UserControl> _toolViews = new();

        public MainWindow()
        {
            InitializeComponent();

            // Mặc định chọn tool đầu tiên
            if (ToolListBox.Items.Count > 0)
                ToolListBox.SelectedIndex = 0;
        }

        private void ToolListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ToolListBox.SelectedItem is not ListBoxItem item) return;

            string toolTag = item.Tag?.ToString() ?? "";

            // Lấy hoặc tạo view cho tool
            if (!_toolViews.ContainsKey(toolTag))
            {
                _toolViews[toolTag] = toolTag switch
                {
                    // === ĐĂNG KÝ TOOL MỚI Ở ĐÂY ===
                    "OcrTool" => new OcrToolView(),
                    "ImageToJsonTool" => new TextToJsonToolView(),

                    _ => CreatePlaceholder(toolTag)
                };
            }

            ContentArea.Content = _toolViews[toolTag];
        }

        private static UserControl CreatePlaceholder(string toolName)
        {
            var uc = new UserControl();
            uc.Content = new TextBlock
            {
                Text = $"Tool '{toolName}' chưa được implement.",
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = System.Windows.Media.Brushes.Gray
            };
            return uc;
        }
    }
}
