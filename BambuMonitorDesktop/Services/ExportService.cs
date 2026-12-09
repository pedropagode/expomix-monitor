using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed class ExportService
{
    public void ExportJobsCsv(string filePath, IEnumerable<PrintJobRecord> jobs)
    {
        var sb = new StringBuilder();
        sb.AppendLine("DataInicio;DataFim;Impressora;Trabalho;Material;DuracaoMin;FilamentoG;OrigemMedicao;CustoFilamentoBRL;CustoEnergiaBRL;CustoOperacionalBRL;CustoTotalBRL;Estado;Modo");
        foreach (var j in jobs)
        {
            sb.AppendLine(string.Join(";",
                Csv(j.StartedAt.ToString("yyyy-MM-dd HH:mm")),
                Csv(j.EndedAt?.ToString("yyyy-MM-dd HH:mm") ?? ""),
                Csv(j.PrinterName),
                Csv(j.JobName),
                Csv(j.Material),
                j.DurationMinutes.ToString(CultureInfo.InvariantCulture),
                j.FilamentGrams.ToString("0.0", CultureInfo.InvariantCulture),
                Csv(j.MeasurementSourceLabel),
                j.FilamentCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.EnergyCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.OperationalCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.TotalCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                Csv(j.OutcomeLabel),
                j.IsDemo ? "DEMO" : "REAL"));
        }
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
    }

    public void ExportJobsExcel(string filePath, IEnumerable<PrintJobRecord> jobs)
    {
        var rows = new List<string[]>
        {
            new[] { "Data Início", "Impressora", "Trabalho", "Material", "Duração (min)", "Filamento (g)", "Origem", "Custo Filamento (R$)", "Custo Energia (R$)", "Custo Operacional (R$)", "Custo Total (R$)", "Estado", "Origem Dados" }
        };

        foreach (var j in jobs)
        {
            rows.Add(new[]
            {
                j.StartedAt.ToString("dd/MM/yyyy HH:mm"),
                j.PrinterName,
                j.JobName,
                j.Material,
                j.DurationMinutes.ToString(CultureInfo.InvariantCulture),
                j.FilamentGrams.ToString("0.0", CultureInfo.InvariantCulture),
                j.MeasurementSourceLabel,
                j.FilamentCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.EnergyCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.OperationalCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.TotalCostBrl.ToString("0.00", CultureInfo.InvariantCulture),
                j.OutcomeLabel,
                j.IsDemo ? "DEMO" : "REAL"
            });
        }

        WriteMinimalXlsx(filePath, "Historico", rows);
    }

    public void ExportJobsPdf(string filePath, IEnumerable<PrintJobRecord> jobs)
    {
        var list = jobs.ToList();
        const int pageWidth = 842; // A4 Landscape
        const int pageHeight = 595;
        const int rowsPerPage = 32;

        var pagesContent = new List<string>();
        int totalPages = Math.Max(1, (int)Math.Ceiling(list.Count / (double)rowsPerPage));

        for (int p = 0; p < totalPages; p++)
        {
            var sb = new StringBuilder();
            double y = pageHeight - 40;

            sb.AppendLine("BT");
            sb.AppendLine($"/F2 15 Tf 32 {y:0} Td ({PdfEsc("EXPOMIX BAMBU - Relatório de Produção e Custos")}) Tj");
            sb.AppendLine("ET");
            y -= 18;

            var summary = $"Gerado em {DateTime.Now:dd/MM/yyyy HH:mm} | Registros: {list.Count} | Custo total: R$ {list.Sum(x => x.TotalCostBrl):0.00} | Página {p + 1}/{totalPages}";
            sb.AppendLine("BT");
            sb.AppendLine($"/F1 9 Tf 32 {y:0} Td ({PdfEsc(summary)}) Tj");
            sb.AppendLine("ET");
            y -= 20;

            // Header bar
            sb.AppendLine($"0.91 0.93 0.96 rg 32 {y - 4:0} {pageWidth - 64} 16 re f");
            sb.AppendLine("0 0 0 rg");
            WritePdfRow(sb, y, "/F2", 8.5, "Data", "Impressora", "Trabalho", "Mat.", "Dur.", "Fil.", "Total", "Estado", "Modo");
            y -= 16;

            foreach (var j in list.Skip(p * rowsPerPage).Take(rowsPerPage))
            {
                WritePdfRow(
                    sb, y, "/F1", 8,
                    j.StartedAt.ToString("dd/MM HH:mm"),
                    Truncate(j.PrinterName, 18),
                    Truncate(j.JobName, 34),
                    j.Material,
                    j.DurationDisplay,
                    $"{j.FilamentGrams:0.#}g",
                    $"R$ {j.TotalCostBrl:0.00}",
                    j.OutcomeLabel,
                    j.IsDemo ? "DEMO" : "REAL");
                y -= 14;
            }

            pagesContent.Add(sb.ToString());
        }

        WritePdfDocument(filePath, pageWidth, pageHeight, pagesContent);
    }

    private static void WritePdfRow(
        StringBuilder sb, double y, string font, double size,
        string c1, string c2, string c3, string c4, string c5, string c6, string c7, string c8, string c9)
    {
        var cols = new (int X, string Text)[]
        {
            (36, c1), (112, c2), (225, c3), (425, c4), (470, c5), (525, c6), (580, c7), (655, c8), (740, c9)
        };
        foreach (var (x, text) in cols)
        {
            sb.AppendLine($"BT {font} {size.ToString(CultureInfo.InvariantCulture)} Tf {x} {y:0} Td ({PdfEsc(text)}) Tj ET");
        }
    }

    private static void WritePdfDocument(string filePath, int width, int height, List<string> pageStreams)
    {
        var objects = new List<string>();
        int font1Obj = 3;
        int font2Obj = 4;
        int firstPageObj = 5;

        var kidsRefs = new StringBuilder();
        for (int i = 0; i < pageStreams.Count; i++)
        {
            kidsRefs.Append($"{firstPageObj + i * 2} 0 R ");
        }

        objects.Add("<< /Type /Catalog /Pages 2 0 R >>"); // 1
        objects.Add($"<< /Type /Pages /Kids [ {kidsRefs}] /Count {pageStreams.Count} >>"); // 2
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"); // 3
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"); // 4

        for (int i = 0; i < pageStreams.Count; i++)
        {
            int contentObj = firstPageObj + i * 2 + 1;
            var stream = pageStreams[i];
            var streamByteCount = Encoding.GetEncoding(1252).GetByteCount(stream);

            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << /Font << /F1 {font1Obj} 0 R /F2 {font2Obj} 0 R >> >> /Contents {contentObj} 0 R >>");
            objects.Add($"<< /Length {streamByteCount} >>\nstream\n{stream}endstream");
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var enc = Encoding.GetEncoding(1252);

        using var ms = new MemoryStream();
        void WriteAscii(string s) => ms.Write(enc.GetBytes(s));

        WriteAscii("%PDF-1.4\n");
        var offsets = new List<long> { 0 };

        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            WriteAscii($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        long xrefPos = ms.Position;
        WriteAscii($"xref\n0 {objects.Count + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int i = 1; i <= objects.Count; i++)
        {
            WriteAscii($"{offsets[i]:0000000000} 00000 n \n");
        }
        WriteAscii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF");

        File.WriteAllBytes(filePath, ms.ToArray());
    }

    private static string PdfEsc(string s) =>
        (s ?? string.Empty)
        .Replace("\\", "\\\\")
        .Replace("(", "\\(")
        .Replace(")", "\\)");

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..(max - 1)] + "...");

    private static string Csv(string value) =>
        "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

    private static void WriteMinimalXlsx(string filePath, string sheetName, List<string[]> rows)
    {
        if (File.Exists(filePath)) File.Delete(filePath);
        using var zip = ZipFile.Open(filePath, ZipArchiveMode.Create);

        WriteZipEntry(zip, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
            </Types>
            """);

        WriteZipEntry(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);

        WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
            </Relationships>
            """);

        WriteZipEntry(zip, "xl/workbook.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>
                <sheet name="{SecurityElement.Escape(sheetName)}" sheetId="1" r:id="rId1"/>
              </sheets>
            </workbook>
            """);

        var sheetSb = new StringBuilder();
        sheetSb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
        for (int r = 0; r < rows.Count; r++)
        {
            sheetSb.Append($"<row r=\"{r + 1}\">");
            var cols = rows[r];
            for (int c = 0; c < cols.Length; c++)
            {
                var cellRef = $"{ColName(c)}{r + 1}";
                var text = SecurityElement.Escape(cols[c] ?? string.Empty);
                sheetSb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"><is><t>{text}</t></is></c>");
            }
            sheetSb.Append("</row>");
        }
        sheetSb.Append("</sheetData></worksheet>");
        WriteZipEntry(zip, "xl/worksheets/sheet1.xml", sheetSb.ToString());
    }

    private static string ColName(int index)
    {
        var dividend = index + 1;
        var name = string.Empty;
        while (dividend > 0)
        {
            var mod = (dividend - 1) % 26;
            name = Convert.ToChar('A' + mod) + name;
            dividend = (dividend - mod) / 26;
        }
        return name;
    }

    private static void WriteZipEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }
}
