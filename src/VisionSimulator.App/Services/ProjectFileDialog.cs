using Microsoft.Win32;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.App.Services;

/// <summary>Project file selection; the interface allows testing the ViewModel without system dialogs.</summary>
public interface IProjectFileDialog
{
    string? PickProjectFile();

    string? PickSchemaReportFile(string suggestedName);

    string? PickProfileFile();
}

public sealed class ProjectFileDialog : IProjectFileDialog
{
    public string? PickProfileFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = AppText.Dialog_LoadProfile,
            Filter = AppText.Dialog_ProfileFilter,
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickSchemaReportFile(string suggestedName)
    {
        var dialog = new SaveFileDialog
        {
            Title = AppText.Dialog_ExportSchema,
            Filter = AppText.Dialog_MarkdownFilter,
            FileName = suggestedName,
            AddExtension = true,
            OverwritePrompt = true,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickProjectFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = AppText.Dialog_LoadProject,
            Filter = AppText.Dialog_ProjectFilter,
            CheckFileExists = true,
            Multiselect = false,
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
