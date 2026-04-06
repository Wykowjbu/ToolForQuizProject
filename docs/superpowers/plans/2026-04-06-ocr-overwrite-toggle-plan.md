# OCR Overwrite Toggle Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a CheckBox to the OCR Tool UI that controls whether existing `.txt` files should be overwritten.

**Architecture:** Modifies the existing WPF UserControl (`OcrToolView.xaml`) to add a CheckBox, and updates its code-behind (`OcrToolView.xaml.cs`) to check this state and potentially skip existing files within the `Parallel.ForEachAsync` OCR processing loop.

**Tech Stack:** C# 12, WPF, .NET 8

---

### Task 1: Add CheckBox to UI

**Files:**
- Modify: `Tools/OcrTool/OcrToolView.xaml`

- [ ] **Step 1: Add the CheckBox to XAML**

In `Tools/OcrTool/OcrToolView.xaml`, locate the thread configuration `StackPanel` (around line 73) and add the `CheckBox` before the `OcrLanguageText` `TextBlock`.

```xml
            <!-- CẤU HÌNH THREAD -->
            <StackPanel Orientation="Horizontal" Margin="0,0,0,15">
                <TextBlock Text="Số luồng xử lý:" VerticalAlignment="Center" Margin="0,0,8,0"/>
                <ComboBox x:Name="ThreadCountBox" Width="70" FontSize="13" SelectedIndex="3">
                    <ComboBoxItem Content="1"/>
                    <ComboBoxItem Content="2"/>
                    <ComboBoxItem Content="4"/>
                    <ComboBoxItem Content="8"/>
                    <ComboBoxItem Content="16"/>
                </ComboBox>

                <CheckBox x:Name="OverwriteExistingCheckBox"
                          Content="Ghi đè file .txt đã tồn tại"
                          IsChecked="True"
                          Margin="20,0,0,0"
                          VerticalAlignment="Center"/>

                <TextBlock x:Name="OcrLanguageText"
                           VerticalAlignment="Center" Margin="30,0,0,0"
                           FontSize="12" Foreground="Gray"/>
            </StackPanel>
```

- [ ] **Step 2: Compile to verify UI changes**

Run: `dotnet build`
Expected: Build succeeds with 0 errors.

- [ ] **Step 3: Commit**

```bash
git add Tools/OcrTool/OcrToolView.xaml
git commit -m "feat: add OverwriteExistingCheckBox to OcrToolView UI"
```

---

### Task 2: Implement Skip Logic in Code-Behind

**Files:**
- Modify: `Tools/OcrTool/OcrToolView.xaml.cs`

- [ ] **Step 1: Update code-behind to use CheckBox state**

In `Tools/OcrTool/OcrToolView.xaml.cs`, modify the `StartButton_Click` method:
1. Capture the `IsChecked` state before the `Parallel.ForEachAsync` loop.
2. Add a `skipped` counter.
3. Add check inside the loop to skip processing if file exists and `overwriteExisting` is false.
4. Update final stats text.

```csharp
// 1. Declare 'skipped' around line 133
            int success = 0;
            int failed = 0;
            int processed = 0;
            int skipped = 0; // NEW COUNTER
            var stopwatch = Stopwatch.StartNew();

// ... (code handling Tesseract check)

// 2. Capture overwrite state around line 152
            bool useTesseract = EngineBox.SelectedIndex == 1;
            string tessDataPath = TessDataBox.Text.Trim();
            bool overwriteExisting = OverwriteExistingCheckBox.IsChecked == true; // NEW STATE

// ... inside Parallel.ForEachAsync body around line 164

                        string relativePath = Path.GetRelativePath(rootPath, imagePath);
                        string txtPath = Path.ChangeExtension(imagePath, ".txt");

                        // 3. NEW SKIP LOGIC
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
// ... 
```

- [ ] **Step 2: Update Final Stats text**

Around line 249, update the `StatsText.Text` assignment and final log:

```csharp
            // Final stats
            double speed = processed > 0 ? processed / stopwatch.Elapsed.TotalSeconds : 0;
            StatsText.Text = $"Thoi gian: {stopwatch.Elapsed:mm\:ss\.fff}  |  \u2713 {success}  |  \u2717 {failed}  |  ⏭ {skipped}  |  {speed:F1} anh/giay";
            AddLog($"\nHOAN TAT OCR - Thanh cong: {success}, Bỏ qua: {skipped}, That bai: {failed} (Tong: {imageFiles.Count})");
```

- [ ] **Step 3: Update `SetRunningState` to disable the CheckBox**

In the `SetRunningState` method (around line 309), disable the CheckBox when running:

```csharp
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
            OverwriteExistingCheckBox.IsEnabled = !running; // NEW
        }
```

- [ ] **Step 4: Compile to verify code changes**

Run: `dotnet build`
Expected: Build succeeds with 0 errors.

- [ ] **Step 5: Commit**

```bash
git add Tools/OcrTool/OcrToolView.xaml.cs
git commit -m "feat: implement logic to skip existing text files in OCR"
```
