# OCR Overwrite Toggle Design

## Overview
Add a toggle (CheckBox) to the OCR Tool view in the WPF application to allow users to control whether existing `.txt` files should be overwritten during the OCR process.

## Requirements
1. **UI Addition**: Add a `CheckBox` named `OverwriteExistingCheckBox` to `OcrToolView.xaml`.
2. **Logic Implementation**: Update the OCR logic in `OcrToolView.xaml.cs` to check the state of this `CheckBox` before performing OCR on an image.
3. **Behavior**:
   - If the toggle is ON (Checked), the tool will overwrite existing `.txt` files (current behavior).
   - If the toggle is OFF (Unchecked), the tool will skip images that already have a corresponding `.txt` file, logging a message that it was skipped.

## Implementation Details

### UI (`OcrToolView.xaml`)
Add a new `CheckBox` below the OCR Engine configuration panel or within the thread configuration panel.

```xml
<CheckBox x:Name="OverwriteExistingCheckBox"
          Content="Ghi đè file .txt đã tồn tại"
          IsChecked="True"
          Margin="0,0,15,0"
          VerticalAlignment="Center"/>
```
Place it next to the Thread count configuration.

### Logic (`OcrToolView.xaml.cs`)
1. In `StartButton_Click`, read the state of `OverwriteExistingCheckBox.IsChecked`. Since it's accessed within `Parallel.ForEachAsync`, we need to capture this value in a local variable before the loop starts to avoid cross-thread access exceptions.
   ```csharp
   bool overwriteExisting = OverwriteExistingCheckBox.IsChecked == true;
   ```

2. Inside the `Parallel.ForEachAsync` loop, before doing the OCR work, check if the file exists and if `overwriteExisting` is false.
   ```csharp
   string txtPath = Path.ChangeExtension(imagePath, ".txt");

   if (!overwriteExisting && File.Exists(txtPath))
   {
       int current = Interlocked.Increment(ref processed);
       Interlocked.Increment(ref skipped); // Add a skipped counter

       Dispatcher.Invoke(() =>
       {
           AddLog($"[{current}/{imageFiles.Count}] \u23ED Bo qua {relativePath} (Da ton tai)");
           UpdateProgress(current, imageFiles.Count);
       });
       return; // Skip this file
   }
   ```

3. **Stats Update**: Add a `skipped` counter. Update the final stats output to include the skipped count.

## Trade-offs
- Adding a `skipped` counter provides clearer feedback than bundling skipped files into `success`.

## Review Checklist
- [x] No "TBD" or vague requirements.
- [x] Architecture matches feature description.
- [x] Appropriately scoped.
- [x] No ambiguous requirements.
