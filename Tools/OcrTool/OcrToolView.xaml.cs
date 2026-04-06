using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Windows.Graphics.Imaging;
using Windows.Globalization;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Tesseract; // Thêm Tesseract

namespace ToolForQuizProject.Tools.OcrTool
{
    public partial class OcrToolView : UserControl
    {
        private CancellationTokenSource? _cts;
        private bool _isRunning;

        private static readonly string[] ImageExtensions =
            { ".webp", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tiff", ".tif" };

        public OcrToolView()
        {
            InitializeComponent();
            EngineBox.SelectedIndex = 0; // Chọn Windows OCR mặc định
            DetectOcrLanguage();
        }

        private void EngineBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TessDataLabel == null || TessDataPanel == null || OcrLanguageText == null) return;

            if (EngineBox.SelectedIndex == 1) // Tesseract
            {
                TessDataLabel.Visibility = Visibility.Visible;
                TessDataPanel.Visibility = Visibility.Visible;
                OcrLanguageText.Visibility = Visibility.Collapsed;
            }
            else // Windows OCR
            {
                TessDataLabel.Visibility = Visibility.Collapsed;
                TessDataPanel.Visibility = Visibility.Collapsed;
                OcrLanguageText.Visibility = Visibility.Visible;
                DetectOcrLanguage();
            }
        }

        private void BrowseTessDataButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Chọn thư mục tessdata"
            };

            if (dialog.ShowDialog() == true)
            {
                TessDataBox.Text = dialog.FolderName;
            }
        }

        // ===== Detect OCR language on load =====
        private void DetectOcrLanguage()
        {
            var viLang = new Language("vi");
            if (OcrEngine.IsLanguageSupported(viLang))
            {
                OcrLanguageText.Text = "Ngon ngu OCR: Tieng Viet (vi) \u2713";
                OcrLanguageText.Foreground = new SolidColorBrush(Colors.Green);
            }
            else
            {
                var enLang = new Language("en");
                if (OcrEngine.IsLanguageSupported(enLang))
                {
                    OcrLanguageText.Text = "Ngon ngu OCR: English (en) - Chua cai tieng Viet";
                    OcrLanguageText.Foreground = new SolidColorBrush(Colors.Orange);
                }
                else
                {
                    OcrLanguageText.Text = "Khong tim thay ngon ngu OCR!";
                    OcrLanguageText.Foreground = new SolidColorBrush(Colors.Red);
                }
            }
        }

        // ===== Browse folder =====
        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Chon thu muc chua anh"
            };

            if (dialog.ShowDialog() == true)
            {
                FolderPathBox.Text = dialog.FolderName;
            }
        }

        // ===== Start OCR =====
        private async void StartButton_Click(object sender, RoutedEventArgs e)
        {
            string rootPath = FolderPathBox.Text.Trim();
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                MessageBox.Show("Vui long chon thu muc hop le!", "Loi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Parse thread count
            int maxParallel = int.Parse(((ComboBoxItem)ThreadCountBox.SelectedItem).Content.ToString()!);

            // Find all image files
            var imageFiles = new List<string>();
            foreach (var ext in ImageExtensions)
            {
                imageFiles.AddRange(Directory.GetFiles(rootPath, $"*{ext}", SearchOption.AllDirectories));
            }
            imageFiles.Sort();

            if (imageFiles.Count == 0)
            {
                MessageBox.Show("Khong tim thay file anh nao trong thu muc nay!", "Thong bao", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Setup UI
            SetRunningState(true);
            LogListBox.Items.Clear();
            ProgressBar.Maximum = imageFiles.Count;
            ProgressBar.Value = 0;
            ProgressText.Text = $"0/{imageFiles.Count} (0%)";
            StatsText.Text = "";

            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            // Determine OCR language
            var viLang = new Language("vi");

            int success = 0;
            int failed = 0;
            int processed = 0;
            int skipped = 0;
            var stopwatch = Stopwatch.StartNew();

            bool useTesseract = EngineBox.SelectedIndex == 1;
            string tessDataPath = TessDataBox.Text.Trim();
            bool overwriteExisting = OverwriteExistingCheckBox.IsChecked == true;

            if (useTesseract)
            {
                if (string.IsNullOrEmpty(tessDataPath) || !Directory.Exists(tessDataPath) || !File.Exists(Path.Combine(tessDataPath, "vie.traineddata")))
                {
                    MessageBox.Show("Không tìm thấy vie.traineddata trong thư mục tessdata!\nVui lòng tải và cài đặt Tesseract OCR với tiếng Việt.", "Lỗi Tesseract", MessageBoxButton.OK, MessageBoxImage.Error);
                    SetRunningState(false);
                    return;
                }
                AddLog($"Sử dụng Tesseract OCR (tessdata: {tessDataPath})");
            }
            else
            {
                AddLog("Sử dụng Windows OCR");
            }

            AddLog($"Bat dau xu ly {imageFiles.Count} file anh voi {maxParallel} luong...");

            try
            {
                await Parallel.ForEachAsync(
                    imageFiles,
                    new ParallelOptions { MaxDegreeOfParallelism = maxParallel, CancellationToken = token },
                    async (imagePath, ct) =>
                    {
                        string relativePath = Path.GetRelativePath(rootPath, imagePath);
                        string txtPath = Path.ChangeExtension(imagePath, ".txt");

                        if (!overwriteExisting && File.Exists(txtPath))
                        {
                            int current = Interlocked.Increment(ref processed);
                            Interlocked.Increment(ref skipped);

                            Dispatcher.Invoke(() =>
                            {
                                AddLog($"[{current}/{imageFiles.Count}] ⏭ Bỏ qua {relativePath} (Đã tồn tại)");
                                UpdateProgress(current, imageFiles.Count);
                            });
                            return;
                        }

                        try
                        {
                            string resultText = "";

                            if (useTesseract)
                            {
                                // Tesseract OCR Engine (chạy đồng bộ nhưng trong thread của Parallel)
                                await Task.Run(() =>
                                {
                                    using var engine = new TesseractEngine(tessDataPath, "vie", EngineMode.Default);
                                    using var img = Pix.LoadFromFile(imagePath);
                                    using var page = engine.Process(img);
                                    resultText = page.GetText();
                                }, ct);
                            }
                            else
                            {
                                // Windows OCR Engine
                                byte[] fileBytes = await File.ReadAllBytesAsync(imagePath, ct);

                                using var randomAccessStream = new InMemoryRandomAccessStream();
                                await randomAccessStream.WriteAsync(fileBytes.AsBuffer());
                                randomAccessStream.Seek(0);

                                var decoder = await BitmapDecoder.CreateAsync(randomAccessStream);
                                var softwareBitmap = await decoder.GetSoftwareBitmapAsync();

                                OcrEngine? localEngine;
                                if (OcrEngine.IsLanguageSupported(viLang))
                                    localEngine = OcrEngine.TryCreateFromLanguage(viLang);
                                else
                                    localEngine = OcrEngine.TryCreateFromUserProfileLanguages();

                                if (localEngine == null)
                                    throw new Exception("Khong the tao OCR engine");

                                var result = await localEngine.RecognizeAsync(softwareBitmap);
                                resultText = result.Text;
                            }

                            // XỬ LÝ TEXT: Xoá dòng trống thừa thãi
                            if (!string.IsNullOrWhiteSpace(resultText))
                            {
                                // Tách thành các dòng, loại bỏ dòng nào chỉ có khoảng trắng,
                                // và gộp lại với đúng 1 dấu xuống dòng (thay vì 2-3 dấu liên tiếp)
                                var lines = resultText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None)
                                                      .Select(l => l.Trim())
                                                      .Where(l => !string.IsNullOrWhiteSpace(l));
                                resultText = string.Join(Environment.NewLine, lines);
                            }

                            // Save text
                            await File.WriteAllTextAsync(txtPath, resultText, System.Text.Encoding.UTF8, ct);

                            int current = Interlocked.Increment(ref processed);
                            Interlocked.Increment(ref success);

                            Dispatcher.Invoke(() =>
                            {
                                AddLog($"[{current}/{imageFiles.Count}] \u2713 {relativePath} ({resultText.Length} ky tu)");
                                UpdateProgress(current, imageFiles.Count);
                            });
                        }
                        catch (OperationCanceledException)
                        {
                            throw; // Let it propagate to stop Parallel.ForEachAsync
                        }
                        catch (Exception ex)
                        {
                            int current = Interlocked.Increment(ref processed);
                            Interlocked.Increment(ref failed);

                            Dispatcher.Invoke(() =>
                            {
                                AddLog($"[{current}/{imageFiles.Count}] \u2717 {relativePath} - LOI: {ex.Message}");
                                UpdateProgress(current, imageFiles.Count);
                            });
                        }
                    }
                );
            }
            catch (OperationCanceledException)
            {
                AddLog("\n--- DA DUNG ---");
            }

            stopwatch.Stop();

            // Final stats
            double speed = processed > 0 ? processed / stopwatch.Elapsed.TotalSeconds : 0;
            StatsText.Text = $"Thoi gian: {stopwatch.Elapsed:mm\\:ss\\.fff}  |  \u2713 {success}  |  \u2717 {failed}  |  ⏭ {skipped}  |  {speed:F1} anh/giay";
            AddLog($"\nHOAN TAT OCR - Thanh cong: {success}, Bỏ qua: {skipped}, That bai: {failed} (Tong: {imageFiles.Count})");

            // === BƯỚC 2: Gộp tất cả .txt thành all-text.md ===
            if (success > 0)
            {
                AddLog("\nDang gop tat ca file .txt thanh all-text.md...");
                MergeAllTextFiles(rootPath);
            }

            SetRunningState(false);
        }

        // ===== Gộp tất cả .txt thành all-text.md (MỖI SUBFOLDER RIÊNG) =====
        private void MergeAllTextFiles(string rootPath)
        {
            // Lấy tất cả folder (bao gồm gốc)
            var allFolders = Directory.GetDirectories(rootPath, "*", SearchOption.AllDirectories).ToList();
            allFolders.Insert(0, rootPath);

            int totalMerged = 0;

            foreach (var folder in allFolders)
            {
                // Chỉ lấy .txt trong ĐÚNG folder này (không đệ quy)
                var txtFiles = Directory.GetFiles(folder, "*.txt", SearchOption.TopDirectoryOnly)
                    .Where(f => !Path.GetFileName(f).Equals("all-text.md", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (txtFiles.Count == 0) continue;

                string folderName = Path.GetRelativePath(rootPath, folder);
                if (folderName == ".") folderName = new DirectoryInfo(folder).Name;

                // Sắp xếp: file có số → theo số, không có số → cuối
                var withNumber = new List<(int number, string path)>();
                var withoutNumber = new List<string>();

                foreach (var file in txtFiles)
                {
                    string fileName = Path.GetFileNameWithoutExtension(file);
                    var match = Regex.Match(fileName, @"(\d+)");
                    if (match.Success)
                        withNumber.Add((int.Parse(match.Groups[1].Value), file));
                    else
                        withoutNumber.Add(file);
                }

                var sorted = withNumber.OrderBy(x => x.number).Select(x => x.path).ToList();
                sorted.AddRange(withoutNumber.OrderBy(x => Path.GetFileName(x)));

                int nextNumber = withNumber.Count > 0 ? withNumber.Max(x => x.number) + 1 : 1;

                // Gộp
                var sb = new StringBuilder();
                sb.AppendLine($"# {folderName}");
                sb.AppendLine();

                int count = 0;
                foreach (var file in sorted)
                {
                    string fileName = Path.GetFileNameWithoutExtension(file);
                    string content = File.ReadAllText(file, Encoding.UTF8).Trim();
                    if (string.IsNullOrWhiteSpace(content)) continue;

                    var numMatch = Regex.Match(fileName, @"(\d+)");
                    int displayNumber = numMatch.Success ? int.Parse(numMatch.Groups[1].Value) : nextNumber++;

                    count++;
                    sb.AppendLine($"## Câu {displayNumber}");
                    sb.AppendLine();
                    sb.AppendLine(content);
                    sb.AppendLine();
                    sb.AppendLine("---");
                    sb.AppendLine();
                }

                if (count == 0) continue;

                string outputPath = Path.Combine(folder, "all-text.md");
                File.WriteAllText(outputPath, sb.ToString(), Encoding.UTF8);
                totalMerged++;
                AddLog($"\u2713 {folderName}: gop {count} cau -> all-text.md");
            }

            AddLog($"\nTong cong: {totalMerged} folder da tao all-text.md");
        }

        // ===== Stop =====
        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
        }

        // ===== Helpers =====
        private void SetRunningState(bool running)
        {
            _isRunning = running;
            StartButton.IsEnabled = !running;
            StopButton.IsEnabled = running;
            BrowseButton.IsEnabled = !running;
            ThreadCountBox.IsEnabled = !running;
            EngineBox.IsEnabled = !running;
            TessDataBox.IsEnabled = !running;
            BrowseTessDataButton.IsEnabled = !running;
            OverwriteExistingCheckBox.IsEnabled = !running;
        }

        private void UpdateProgress(int current, int total)
        {
            ProgressBar.Value = current;
            int percent = (int)((double)current / total * 100);
            ProgressText.Text = $"{current}/{total} ({percent}%)";
        }

        private void AddLog(string message)
        {
            LogListBox.Items.Add(message);
            // Auto scroll to bottom
            LogListBox.ScrollIntoView(LogListBox.Items[^1]);
        }
    }
}
