using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace ToolForQuizProject.Tools.TextToJsonTool
{
    public partial class TextToJsonToolView : UserControl
    {
        private CancellationTokenSource? _cts;

        public TextToJsonToolView()
        {
            InitializeComponent();
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Chon thu muc goc"
            };
            if (dialog.ShowDialog() == true)
                FolderPathBox.Text = dialog.FolderName;
        }

        private async void StartButton_Click(object sender, RoutedEventArgs e)
        {
            string rootPath = FolderPathBox.Text.Trim();
            if (string.IsNullOrEmpty(rootPath) || !Directory.Exists(rootPath))
            {
                MessageBox.Show("Vui long chon thu muc hop le!", "Loi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string apiUrl = ApiUrlBox.Text.Trim();
            string apiKey = ApiKeyBox.Text.Trim();
            string model = ModelBox.Text.Trim();

            if (string.IsNullOrEmpty(apiUrl))
            {
                MessageBox.Show("Vui long nhap API URL!", "Loi", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetRunningState(true);
            LogListBox.Items.Clear();
            StatsText.Text = "";
            ProgressBar.Value = 0;
            ProgressText.Text = "";

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            var stopwatch = Stopwatch.StartNew();

            int successFolders = 0;
            int failedFolders = 0;
            int skippedFolders = 0;

            try
            {
                using var client = new HttpClient();
                if (!string.IsNullOrEmpty(apiKey))
                    client.DefaultRequestHeaders.Add("Authorization", apiKey);
                client.Timeout = TimeSpan.FromMinutes(5);

                // Tìm tất cả folder có file all-text.md hoặc .txt
                var allFolders = Directory.GetDirectories(rootPath, "*", SearchOption.AllDirectories).ToList();
                allFolders.Insert(0, rootPath);

                // Lọc folder có text file để xử lý
                var foldersToProcess = new List<(string folder, string textFile)>();
                foreach (var folder in allFolders)
                {
                    // Ưu tiên all-text.md, nếu không có thì tìm .txt
                    string allTextPath = Path.Combine(folder, "all-text.md");
                    if (File.Exists(allTextPath))
                    {
                        foldersToProcess.Add((folder, allTextPath));
                    }
                    else
                    {
                        // Gộp tất cả .txt trong folder này thành 1 chuỗi
                        var txtFiles = Directory.GetFiles(folder, "*.txt", SearchOption.TopDirectoryOnly);
                        if (txtFiles.Length > 0)
                            foldersToProcess.Add((folder, "")); // "" = cần đọc nhiều .txt
                    }
                }

                if (foldersToProcess.Count == 0)
                {
                    AddLog("Khong tim thay folder nao co all-text.md hoac file .txt!");
                    SetRunningState(false);
                    return;
                }

                ProgressBar.Maximum = foldersToProcess.Count;
                AddLog($"Tim thay {foldersToProcess.Count} folder co text. Bat dau xu ly...\n");

                for (int fi = 0; fi < foldersToProcess.Count; fi++)
                {
                    token.ThrowIfCancellationRequested();

                    var (folder, textFile) = foldersToProcess[fi];
                    string folderName = new DirectoryInfo(folder).Name;
                    string outputPath = Path.Combine(folder, "question.json");

                    // Kiểm tra đã xử lý chưa
                    if (File.Exists(outputPath))
                    {
                        AddLog($"[BO QUA] {folderName} - da co question.json");
                        skippedFolders++;
                        UpdateProgress(fi + 1, foldersToProcess.Count);
                        continue;
                    }

                    // Đọc text content
                    string textContent;
                    if (!string.IsNullOrEmpty(textFile))
                    {
                        textContent = await File.ReadAllTextAsync(textFile, token);
                    }
                    else
                    {
                        // Gộp nhiều .txt
                        var txtFiles = Directory.GetFiles(folder, "*.txt", SearchOption.TopDirectoryOnly)
                            .OrderBy(f => ExtractNumber(f))
                            .ToList();
                        var sb = new StringBuilder();
                        foreach (var tf in txtFiles)
                        {
                            string content = await File.ReadAllTextAsync(tf, token);
                            if (!string.IsNullOrWhiteSpace(content))
                            {
                                sb.AppendLine(content.Trim());
                                sb.AppendLine();
                            }
                        }
                        textContent = sb.ToString();
                    }

                    if (string.IsNullOrWhiteSpace(textContent))
                    {
                        AddLog($"[BO QUA] {folderName} - text rong");
                        skippedFolders++;
                        UpdateProgress(fi + 1, foldersToProcess.Count);
                        continue;
                    }

                    AddLog($"[DANG XU LY] {folderName} ({textContent.Length} ky tu)");

                    // Detect mode và build prompt
                    string mode = DetectMode(folder);
                    string prompt = BuildPromptForMode(mode, folderName, textContent);

                    // Gửi API
                    int maxRetries = 3;
                    bool success = false;
                    var folderStopwatch = Stopwatch.StartNew();

                    for (int attempt = 1; attempt <= maxRetries; attempt++)
                    {
                        try
                        {
                            var requestBody = new
                            {
                                model = model,
                                stream = false,
                                messages = new[]
                                {
                                    new
                                    {
                                        role = "user",
                                        content = prompt
                                    }
                                }
                            };

                            string jsonPayload = JsonSerializer.Serialize(requestBody);
                            var response = await client.PostAsync(apiUrl,
                                new StringContent(jsonPayload, Encoding.UTF8, "application/json"), token);
                            response.EnsureSuccessStatusCode();

                            string responseString = await response.Content.ReadAsStringAsync(token);
                            using var doc = JsonDocument.Parse(responseString);

                            if (!doc.RootElement.TryGetProperty("choices", out var choicesProp))
                                throw new Exception("API khong tra ve 'choices'");

                            string aiContent = choicesProp[0].GetProperty("message").GetProperty("content").GetString()!;
                            string cleanJson = ExtractJsonFromText(aiContent);
                            var parsedJson = JsonNode.Parse(cleanJson)?.AsObject();

                            if (parsedJson != null)
                            {
                                parsedJson["mode"] = mode;
                                NormalizeQuestionJson(parsedJson, textContent);

                                var options = new JsonSerializerOptions
                                {
                                    WriteIndented = true,
                                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                                };
                                string jsonString = JsonSerializer.Serialize(parsedJson, options);
                                await File.WriteAllTextAsync(outputPath, jsonString, Encoding.UTF8, token);

                                AddLog($"  \u2713 Da luu question.json ({folderStopwatch.Elapsed.TotalSeconds:F1}s)");
                                success = true;
                                successFolders++;
                                break;
                            }
                            else
                            {
                                throw new Exception("Khong parse duoc JSON tu API response");
                            }
                        }
                        catch (OperationCanceledException) when (_cts?.IsCancellationRequested == true)
                        {
                            throw; // User bấm Dừng → thoát luôn
                        }
                        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException || _cts?.IsCancellationRequested != true)
                        {
                            AddLog($"  [TIMEOUT] API khong phan hoi sau 5 phut (Thu lan {attempt}/{maxRetries})");
                            if (attempt < maxRetries)
                                await Task.Delay(3000, token);
                        }
                        catch (OperationCanceledException)
                        {
                            // HttpClient timeout (không phải user bấm Dừng)
                            AddLog($"  [TIMEOUT] API khong phan hoi (Thu lan {attempt}/{maxRetries})");
                            if (attempt < maxRetries)
                                await Task.Delay(3000, token);
                        }
                        catch (Exception ex)
                        {
                            AddLog($"  [CANH BAO] Loi (Thu lan {attempt}/{maxRetries}): {ex.Message}");
                            if (attempt < maxRetries)
                                await Task.Delay(3000, token);
                        }
                    }

                    if (!success)
                    {
                        folderStopwatch.Stop();
                        AddLog($"  \u2717 THAT BAI sau {maxRetries} lan thu ({folderStopwatch.Elapsed.TotalSeconds:F1}s)");
                        failedFolders++;
                    }

                    UpdateProgress(fi + 1, foldersToProcess.Count);
                }
            }
            catch (OperationCanceledException) when (_cts?.IsCancellationRequested == true)
            {
                AddLog("\n--- DA DUNG (ban da nhan nut Dung) ---");
            }
            catch (OperationCanceledException)
            {
                AddLog("\n--- BI HUY (co the do timeout) ---");
            }
            catch (Exception ex)
            {
                AddLog($"[LOI] {ex.Message}");
            }

            stopwatch.Stop();
            string totalTime = stopwatch.Elapsed.TotalMinutes >= 1
                ? $"{stopwatch.Elapsed:mm\\:ss}"
                : $"{stopwatch.Elapsed.TotalSeconds:F1}s";
            StatsText.Text = $"Tong thoi gian: {totalTime}  |  \u2713 {successFolders}  |  \u2717 {failedFolders}  |  Bo qua: {skippedFolders}";
            AddLog($"\nHOAN TAT - Thanh cong: {successFolders}, That bai: {failedFolders}, Bo qua: {skippedFolders} | Tong: {totalTime}");

            SetRunningState(false);
        }

        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            _cts?.Cancel();
        }

        // ===== UI Helpers =====
        private void SetRunningState(bool running)
        {
            StartButton.IsEnabled = !running;
            StopButton.IsEnabled = running;
            BrowseButton.IsEnabled = !running;
            ApiUrlBox.IsEnabled = !running;
            ApiKeyBox.IsEnabled = !running;
            ModelBox.IsEnabled = !running;
        }

        private void UpdateProgress(int current, int total)
        {
            ProgressBar.Value = current;
            int percent = total > 0 ? (int)((double)current / total * 100) : 0;
            ProgressText.Text = $"{current}/{total} folder ({percent}%)";
        }

        private void AddLog(string message)
        {
            LogListBox.Items.Add(message);
            LogListBox.ScrollIntoView(LogListBox.Items[^1]);
        }

        // ===== Logic =====
        private static int ExtractNumber(string filePath)
        {
            string fileName = Path.GetFileNameWithoutExtension(filePath);
            var match = Regex.Match(fileName, @"(\d+)");
            return match.Success ? int.Parse(match.Groups[1].Value) : int.MaxValue;
        }

        private static string DetectMode(string folder)
        {
            string folderName = new DirectoryInfo(folder).Name.ToUpper();
            if (folderName.Contains("READING")) return "READING";
            if (folderName.Contains("WRITING")) return "WRITING";
            if (folderName.Contains("LISTENING")) return "LISTENING";
            if (folderName.Contains("VG")) return "VG";
            if (folderName.Contains("PE")) return "PE";
            if (folderName.Contains("PT")) return "PT";
            return "FE";
        }

        private static string BuildPromptForMode(string mode, string examCode, string textContent)
        {
            string baseInstruction;

            if (mode == "READING")
                baseInstruction = $"Analyze and structure exam '{examCode}'. Return JSON only with mode, passages, and standaloneQuestions. Each reading question must include questionNumber, questionText, questionType, mediaUrl, and answers. questionType must be one of: single, multiple, text. mediaUrl must be null if no image. Each passage must include passageNumber, passageText, and questions.";
            else if (mode == "WRITING")
                baseInstruction = $"Analyze and structure exam '{examCode}'. Return JSON only with mode and tasks. Each task must include taskNumber, taskText, and requirements.";
            else if (mode == "PE")
                baseInstruction = $"Analyze and structure exam '{examCode}'. Return JSON only with mode, introText, and sections. Each section must include sectionLabel, sectionNumber, sectionText, and questions. Each question must include questionNumber, questionText, questionType, mediaUrl, and answers. questionType must be one of: single, multiple, text. mediaUrl must be null if no image.";
            else
                baseInstruction = $"Analyze and structure exam '{examCode}'. Return JSON only with mode and questions. Each question must include questionNumber, questionText, questionType, mediaUrl, and answers. questionType must be one of: single, multiple, text. mediaUrl must be null if no image. Each answer must include label and content (NOT answerLabel).";

            return $@"{baseInstruction}

IMPORTANT: The text below was extracted from images using OCR, so it may contain errors, typos, or incorrect characters. Please:
1. Fix obvious OCR errors and typos
2. Keep the question text as close to the OCR source as possible; do not paraphrase, summarize, or add missing lead-in words like Which/What/The unless they are explicitly present
3. Preserve the original casing of answer contents; do not title-case or sentence-case them
4. Ensure answer choices are properly labeled (A, B, C, D)
5. Keep the original meaning and intent
6. Use only these questionType values: single, multiple, text
7. For each question, include ""mediaUrl"": null when there is no image
8. For each answer option, use ""label"" instead of ""answerLabel""
9. If unsure about a word or phrase, keep the OCR text as-is rather than guessing

CRITICAL - CLOZE / FILL-IN-THE-BLANK DETECTION:
OCR often CANNOT detect underline blanks (_____) in exam images. Many questions are cloze (fill-in-the-blank) where a blank ""_____"" should appear but OCR missed it entirely. You MUST detect and restore these blanks:

- If a question text starts with a lowercase word or a verb/adjective/article that does NOT form a valid sentence start (e.g., ""is a type of..."", ""are used to..."", ""can be found in..."", ""was invented by...""), it almost certainly had a blank ""_____"" before it that OCR missed. Add ""_____"" at the beginning.
- Pattern: ""A(n) [something]"" usually means ""A(n) _____ [something]"" — insert ""_____"" after ""A(n)"".
- If the question looks like a sentence fragment missing a subject (starts with a verb like is/are/was/were/has/have/had/does/did/can/could/will/would/shall/should/may/might/must), prepend ""_____"".
- If the question starts with a preposition or conjunction suggesting it's mid-sentence (""in"", ""of"", ""to"", ""for"", ""with"", ""from"", ""by"", ""at"", ""on""), it likely had a blank before it — prepend ""_____"".
- Common cloze pattern: the question is a sentence where students must choose a word to fill in, with 4 answer options (A/B/C/D) being single words or short phrases.
- When in doubt about whether a blank is missing, ADD ""_____"" rather than leave it out.

Here is the OCR text:

---
{textContent}
---";
        }

        private static string ExtractJsonFromText(string rawText)
        {
            rawText = rawText.Trim();
            var match = Regex.Match(rawText, @"```json\s*(\{.*?\})\s*```", RegexOptions.Singleline);
            if (match.Success)
                return match.Groups[1].Value.Trim();
            match = Regex.Match(rawText, @"\{.*\}", RegexOptions.Singleline);
            return match.Success ? match.Value : rawText;
        }

        private static void NormalizeQuestionJson(JsonObject root, string sourceText)
        {
            NormalizeNode(root, sourceText);
        }

        private static void NormalizeNode(JsonNode? node, string sourceText)
        {
            if (node is JsonObject obj)
            {
                if (obj["questions"] is JsonArray questions)
                    NormalizeQuestionArray(questions, sourceText);

                if (obj["standaloneQuestions"] is JsonArray standaloneQuestions)
                    NormalizeQuestionArray(standaloneQuestions, sourceText);

                foreach (var property in obj.ToList())
                    NormalizeNode(property.Value, sourceText);
            }
            else if (node is JsonArray array)
            {
                foreach (var item in array)
                    NormalizeNode(item, sourceText);
            }
        }

        private static void NormalizeQuestionArray(JsonArray questions, string sourceText)
        {
            foreach (var item in questions)
            {
                if (item is JsonObject question)
                    NormalizeQuestion(question, sourceText);
            }
        }

        private static void NormalizeQuestion(JsonObject question, string sourceText)
        {
            if (!question.ContainsKey("mediaUrl"))
                question["mediaUrl"] = null;

            string? rawQuestionType = question["questionType"]?.GetValue<string>();
            question["questionType"] = NormalizeQuestionType(rawQuestionType);

            string? rawQuestionText = question["questionText"]?.GetValue<string>();
            int? questionNumber = TryParseQuestionNumber(question["questionNumber"]);

            // Kiểm tra answers có phải toàn single word không (dấu hiệu cloze)
            bool answersAreSingleWords = false;
            if (question["answers"] is JsonArray answersForCheck && answersForCheck.Count >= 3)
            {
                int singleWordCount = 0;
                foreach (var ans in answersForCheck)
                {
                    if (ans is JsonObject ansObj)
                    {
                        string? content = ansObj["content"]?.GetValue<string>();
                        if (!string.IsNullOrWhiteSpace(content) && !content.Trim().Contains(' '))
                            singleWordCount++;
                    }
                }
                // Nếu >= 3/4 answer đều là 1 từ → rất có khả năng là cloze
                answersAreSingleWords = singleWordCount >= 3;
            }

            string normalizedQuestionText = NormalizeQuestionText(rawQuestionText, questionNumber, sourceText, answersAreSingleWords);
            question["questionText"] = normalizedQuestionText;

            if (question["answers"] is not JsonArray answers)
                return;

            foreach (var answerNode in answers)
            {
                if (answerNode is not JsonObject answer)
                    continue;

                if (answer["label"] == null && answer["answerLabel"] != null)
                    answer["label"] = answer["answerLabel"]!.DeepClone();

                if (answer["answerLabel"] != null)
                    answer.Remove("answerLabel");
            }
        }

        private static string NormalizeQuestionType(string? rawQuestionType)
        {
            if (string.IsNullOrWhiteSpace(rawQuestionType))
                return "single";

            string normalized = rawQuestionType.Trim().ToLowerInvariant();

            if (normalized is "single" or "multiple" or "text")
                return normalized;

            if (normalized.Contains("multi") || normalized.Contains("multiple") || normalized.Contains("checkbox"))
                return "multiple";

            if (normalized.Contains("text") || normalized.Contains("essay") || normalized.Contains("fill") || normalized.Contains("short") || normalized.Contains("input"))
                return "text";

            return "single";
        }

        private static int? TryParseQuestionNumber(JsonNode? questionNumberNode)
        {
            if (questionNumberNode == null)
                return null;

            try
            {
                return questionNumberNode.GetValue<int>();
            }
            catch
            {
                string? raw = questionNumberNode.GetValue<string>();
                if (int.TryParse(raw, out int parsed))
                    return parsed;
            }

            return null;
        }

        private static string NormalizeQuestionText(string? rawQuestionText, int? questionNumber, string sourceText, bool answersAreSingleWords)
        {
            if (string.IsNullOrWhiteSpace(rawQuestionText))
                return rawQuestionText ?? string.Empty;

            string questionText = rawQuestionText.Trim();
            questionText = Regex.Replace(questionText, @"^\d+\s*[\.)-]?\s*", "");

            // Đã có blank rồi → không cần xử lý
            if (questionText.Contains("_____"))
                return questionText;

            bool hasAnInOcr = ContainsAnHint(sourceText, questionNumber);
            bool isLikelyCloze = IsLikelyCloze(questionText);

            // Nếu answers đều là single word + câu hỏi không phải dạng Wh-question → cloze
            if (!isLikelyCloze && !hasAnInOcr && answersAreSingleWords)
            {
                // Nếu câu hỏi không bắt đầu bằng Wh-word hoặc How → khả năng cao là cloze
                bool isWhQuestion = Regex.IsMatch(questionText, @"^(What|Which|Who|Whom|Whose|Where|When|Why|How)\b", RegexOptions.IgnoreCase);
                if (!isWhQuestion)
                    isLikelyCloze = true;
            }

            if (!isLikelyCloze && !hasAnInOcr)
                return questionText;

            if (hasAnInOcr)
            {
                var anMatch = Regex.Match(questionText, @"\bA\s*\(\s*n\s*\)", RegexOptions.IgnoreCase);
                if (anMatch.Success)
                {
                    string before = questionText[..anMatch.Index];
                    string after = questionText[(anMatch.Index + anMatch.Length)..].TrimStart();
                    return $"{before}A(n) _____ {after}".Trim();
                }

                return $"A(n) _____ {questionText}".Trim();
            }

            return $"_____ {questionText}".Trim();
        }

        private static bool IsLikelyCloze(string questionText)
        {
            // 1. Bắt đầu bằng trợ động từ / be / modal → thiếu chủ ngữ → cloze
            if (Regex.IsMatch(
                questionText,
                @"^(is|are|was|were|be|been|being|has|have|had|do|does|did|can|could|will|would|shall|should|may|might|must)\b",
                RegexOptions.IgnoreCase))
                return true;

            // 2. Bắt đầu bằng giới từ / liên từ → câu bị cắt đầu → cloze
            if (Regex.IsMatch(
                questionText,
                @"^(in|of|to|for|with|from|by|at|on|into|about|between|through|during|after|before|under|over|among|against|within|without|upon|along|across|behind|beyond|beside|beneath|toward|towards|until|since|than|like|unlike|despite|although|because|whereas|while|and|or|but|nor|yet|so)\b",
                RegexOptions.IgnoreCase))
                return true;

            // 3. Bắt đầu bằng chữ thường (không phải câu hỏi hợp lệ thường bắt đầu bằng chữ hoa)
            //    VD: "is a type of..." — chữ thường ở đầu câu = bất thường
            if (questionText.Length > 3 && char.IsLower(questionText[0]))
                return true;

            return false;
        }

        private static bool ContainsAnHint(string sourceText, int? questionNumber)
        {
            if (string.IsNullOrWhiteSpace(sourceText))
                return false;

            string pattern = @"\bA\s*\(\s*n\s*\)\b";

            if (questionNumber == null)
                return Regex.IsMatch(sourceText, pattern, RegexOptions.IgnoreCase);

            string windowPattern = $@"\b{questionNumber.Value}\b(?<segment>[\s\S]{{0,600}})";
            foreach (Match match in Regex.Matches(sourceText, windowPattern, RegexOptions.IgnoreCase))
            {
                string segment = match.Groups["segment"].Value;
                if (Regex.IsMatch(segment, pattern, RegexOptions.IgnoreCase))
                    return true;
            }

            return false;
        }
    }
}
