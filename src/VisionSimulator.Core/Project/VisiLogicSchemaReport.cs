using System.Globalization;
using System.Text;
using VisionSimulator.Core.Localization;
using VisionSimulator.Core.Resources;

namespace VisionSimulator.Core.Project;

/// <summary>Markdown report of the project database schema: tables, columns, types, row counts and read warnings.</summary>
public static class VisiLogicSchemaReport
{
    // [WARNINGS AND CONSEQUENCES]
    // The report contains only the database structure (no values, operand descriptions or file path),
    // so it can be passed on for analysis without disclosing the project content.
    public static string Format(VisiLogicProject project, string runtimeInfo, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(project);

        var text = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        text.AppendLine(TextFormat.Format(CoreText.Report_Title, Path.GetFileName(project.SourcePath)));
        text.AppendLine();
        text.AppendLine(TextFormat.Format(CoreText.Report_Created, createdAt.ToUniversalTime()));
        text.AppendLine(TextFormat.Format(CoreText.Report_Environment, runtimeInfo));
        text.AppendLine(TextFormat.Format(
            CoreText.Report_Controller, project.ControllerModel.Length == 0 ? "?" : project.ControllerModel));
        text.AppendLine(TextFormat.Format(
            CoreText.Report_TableCount, project.Schema.Count, project.Schema.Count(t => t.IsReadBySimulator)));
        text.AppendLine();

        text.AppendLine(CoreText.Report_Tables);
        text.AppendLine();
        text.AppendLine(CoreText.Report_TableHeader);
        text.AppendLine("| :--- | ---: | ---: | :---: |");
        foreach (var table in project.Schema)
        {
            var rows = table.RowCount < 0 ? "?" : table.RowCount.ToString(culture);
            text.AppendLine(culture, $"| {table.Name} | {rows} | {table.Columns.Count} | {(table.IsReadBySimulator ? CoreText.Report_Yes : CoreText.Report_No)} |");
        }

        text.AppendLine();
        text.AppendLine(CoreText.Report_UnreadColumns);
        foreach (var table in project.Schema.Where(t => !t.IsReadBySimulator))
        {
            text.AppendLine();
            text.AppendLine(culture, $"### {table.Name}");
            text.AppendLine();
            text.AppendLine(string.Join(", ", table.Columns.Select(c => $"`{c.Name}` {c.DataType}")));
        }

        text.AppendLine();
        text.AppendLine(CoreText.Report_Warnings);
        text.AppendLine();
        if (project.Warnings.Count == 0)
        {
            text.AppendLine(CoreText.Report_None);
        }
        else
        {
            foreach (var warning in project.Warnings)
            {
                text.AppendLine(culture, $"- {warning}");
            }
        }

        return text.ToString();
    }
}
