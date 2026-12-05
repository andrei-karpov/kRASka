using System.Data;

namespace RasConsole.Core.Models;

public static class RecordSearch
{
    public static void Apply(DataTable table, string text, IEnumerable<string>? fields = null)
    {
        if (text.Length == 0 || table.Columns.Count == 0)
        {
            table.DefaultView.RowFilter = "";
            return;
        }
        var literal = string.Concat(text.Select(c => c switch
        {
            '\'' => "''",
            '[' => "[[]",
            ']' => "[]]",
            '*' => "[*]",
            '%' => "[%]",
            _ => c.ToString()
        }));
        table.DefaultView.RowFilter = string.Join(" OR ", (fields ?? table.Columns.Cast<DataColumn>().Select(c => c.ColumnName)).Select(name =>
            "Convert([" + name.Replace("\\", "\\\\").Replace("]", "\\]") + "], 'System.String') LIKE '%" + literal + "%'"));
    }
}
