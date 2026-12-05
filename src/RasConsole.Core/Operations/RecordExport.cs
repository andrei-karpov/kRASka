using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using RasConsole.Core.Models;

namespace RasConsole.Core.Operations;

public static class RecordExport
{
    public static async Task SaveAsync(string file, IReadOnlyList<RacRecord> rows, IReadOnlyList<string> fields,
        Func<string, string>? label = null, CancellationToken token = default)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".json": await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(rows.Select(r => fields.ToDictionary(f => f, r.Get)), new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false), token); break;
                case ".jsonl": await File.WriteAllLinesAsync(temp, rows.Select(r => JsonSerializer.Serialize(fields.ToDictionary(f => f, r.Get))), new UTF8Encoding(false), token); break;
                case ".csv":
                    static string Quote(string value, bool number = false)
                    {
                        if (!number && value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
                        return "\"" + value.Replace("\"", "\"\"") + "\"";
                    }
                    await File.WriteAllLinesAsync(temp, new[] { string.Join(';', fields.Select(f => Quote(label?.Invoke(f) ?? f))) }
                        .Concat(rows.Select(r => string.Join(';', fields.Select(f => Quote(r.Get(f), RecordTypes.Numeric(f) && RecordTypes.TryNumber(r.Get(f), out _)))))), new UTF8Encoding(true), token); break;
                case ".xlsx": await Task.Run(() => WriteXlsx(temp, rows, fields, label, token), token); break;
                default: throw new ArgumentException("Выберите CSV, XLSX, JSON или JSONL.");
            }
            token.ThrowIfCancellationRequested(); File.Move(temp, file, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static void WriteXlsx(string file, IReadOnlyList<RacRecord> rows, IReadOnlyList<string> fields, Func<string, string>? label, CancellationToken token)
    {
        if (rows.Count > 1_048_575 || fields.Count > 16_384) throw new ArgumentException("Объём превышает предел формата XLSX. Выберите CSV или JSONL.");
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Write(string path, XDocument xml) { using var stream = zip.CreateEntry(path).Open(); using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }); xml.Save(writer); }
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";
        Write("[Content_Types].xml", new(new XElement(ct + "Types", new XElement(ct + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(ct + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(ct + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
            new XElement(ct + "Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")))));
        Write("_rels/.rels", new(new XElement(rel + "Relationships", new XElement(rel + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"), new XAttribute("Target", "xl/workbook.xml")))));
        XNamespace or = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        Write("xl/workbook.xml", new(new XElement(s + "workbook", new XElement(s + "sheets", new XElement(s + "sheet", new XAttribute("name", "Данные"), new XAttribute("sheetId", 1), new XAttribute(or + "id", "rId1"))))));
        Write("xl/_rels/workbook.xml.rels", new(new XElement(rel + "Relationships", new XElement(rel + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", or.NamespaceName + "/worksheet"), new XAttribute("Target", "worksheets/sheet1.xml")))));
        static string Column(int index) { var result = ""; do { result = (char)('A' + index % 26) + result; index = index / 26 - 1; } while (index >= 0); return result; }
        static string Clean(string value) => string.Concat(value.EnumerateRunes().Where(r => r.Value > 0xFFFF || XmlConvert.IsXmlChar((char)r.Value)).Select(r => r.ToString()));
        XElement Row(IEnumerable<string> values, int index, bool header)
        {
            return new(s + "row", new XAttribute("r", index), values.Select((value, column) =>
            {
                var cell = new XElement(s + "c", new XAttribute("r", Column(column) + index));
                if (!header && RecordTypes.Numeric(fields[column]) && RecordTypes.TryNumber(value, out var number)) cell.Add(new XElement(s + "v", number.ToString(CultureInfo.InvariantCulture)));
                else { cell.SetAttributeValue("t", "inlineStr"); cell.Add(new XElement(s + "is", new XElement(s + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Clean(value)))); }
                return cell;
            }));
        }
        var data = new XElement(s + "sheetData", Row(fields.Select(f => label?.Invoke(f) ?? f), 1, true));
        for (var i = 0; i < rows.Count; i++) { token.ThrowIfCancellationRequested(); data.Add(Row(fields.Select(rows[i].Get), i + 2, false)); }
        Write("xl/worksheets/sheet1.xml", new(new XElement(s + "worksheet", data, fields.Count == 0 ? null : new XElement(s + "autoFilter", new XAttribute("ref", "A1:" + Column(fields.Count - 1) + (rows.Count + 1))))));
    }
}
