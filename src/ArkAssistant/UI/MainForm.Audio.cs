using ArkAssistant.Features;

namespace ArkAssistant.UI;

internal sealed partial class MainForm
{
    private async Task GenerateAudioAsync()
    {
        var page = CurrentPage;
        if (page is not (PageId.AudioModels or PageId.Catalog) || Selected is not { } model || !AudioGeneration.CanSelect(model) || authenticationRunning || modelRequestRunning) return;
        string prompt = "", directory = "";
        using (var input = new InputForm("文本生成音频", [new("生成内容，包含完整台词(&P)", "生成内容"),
            new("保存目录(&D)", "保存目录", Path.Combine(settingsStore.DirectoryPath, "generations"))], values =>
        {
            if (string.IsNullOrWhiteSpace(values[0])) throw new FieldException(0, "请输入生成内容和完整台词。");
            try
            {
                if (!Path.IsPathFullyQualified(values[1])) throw new ArgumentException();
                directory = Path.GetFullPath(values[1]);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            { throw new FieldException(1, "请填写有效的绝对目录路径。"); }
            prompt = values[0];
        }))
        {
            input.Submit.Text = "准备预览(&S)";
            input.Submit.AccessibleName = "准备预览";
            if (input.ShowDialog(this) != DialogResult.OK) return;
        }
        var requestGeneration = generation;
        modelRequestRunning = true;
        if (!Content.Focused) Content.Focus();
        Status.Announce("正在核对模型并准备音频预览，尚未提交生成。");
        try
        {
            var operation = await source.PrepareAudioAsync(model, prompt, directory, CurrentScope, lifetime.Token);
            if (IsDisposed || requestGeneration != generation || CurrentPage != page || Selected?.Id != model.Id || !Content.Focused) return;
            using var dialog = new ConfirmationForm("确认生成音频", operation.Description, token => source.GenerateAudioAsync(operation, token));
            dialog.ShowDialog(this);
        }
        catch (UserFacingException ex) { if (!IsDisposed && requestGeneration == generation && CurrentPage == page) Status.Announce(ex.Message); }
        catch (AccountChangedException) { if (!IsDisposed && requestGeneration == generation) { ClearContext(); Status.Announce("账户已改变，请重新进入分类。"); } }
        catch (OperationCanceledException) { }
        finally { modelRequestRunning = false; }
    }
}
