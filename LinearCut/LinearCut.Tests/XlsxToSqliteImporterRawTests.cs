using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Amber.Shared.Services;
using LinearCut.Config;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LinearCut.Tests;

/// <summary>
/// Порт из StageFiller: прямая проверка чтения XmlReader (импортёр) на сыром
/// OOXML-листе для схемы LinearCut (LinearCutColumns): shared/inline строки,
/// числа, ячейки без r, разреженные строки.
/// </summary>
public class XlsxToSqliteImporterRawTests
{
    [Fact]
    public void ReadsSharedInlineAndNumericCells()
    {
        var sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <sheetData>
                <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c></row>
                <row r="2"><c r="A2" t="s"><v>3</v></c><c r="B2" t="inlineStr"><is><t>Название</t></is></c><c r="C2"><v>12.5</v></c></row>
              </sheetData>
            </worksheet>
            """;
        var sst = """
            <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <si><t>Артикул</t></si>
              <si><t>Наименование</t></si>
              <si><t>Длина</t></si>
              <si><r><t>ART-</t></r><r><t>7</t></r></si>
            </sst>
            """;

        using var fx = new RawXlsx(sheet, sst);
        var db = XlsxToSqliteImporter.Import(fx.Path, "Лист1", LinearCutColumns.Definitions);
        try
        {
            using var conn = new SqliteConnection($"Data Source={db};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, name, length FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-7", rdr["article"]);   // shared-строка с несколькими <r> склеена
            Assert.Equal("Название", rdr["name"]);   // inline-строка
            Assert.Equal(12.5, (double)rdr["length"]);// числовая ячейка
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(db);
        }
    }

    [Fact]
    public void CellsWithoutRAttribute_ReadCorrectlyByPosition()
    {
        // По OOXML атрибут r у ячейки необязателен. Без него колонка определяется позицией.
        var sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <sheetData>
                <row><c t="s"><v>0</v></c><c t="s"><v>1</v></c><c t="s"><v>2</v></c></row>
                <row><c t="s"><v>3</v></c><c t="s"><v>4</v></c><c><v>7</v></c></row>
              </sheetData>
            </worksheet>
            """;
        var sst = """
            <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <si><t>Артикул</t></si>
              <si><t>Наименование</t></si>
              <si><t>Длина</t></si>
              <si><t>ART-1</t></si>
              <si><t>Название</t></si>
            </sst>
            """;

        using var fx = new RawXlsx(sheet, sst);
        var db = XlsxToSqliteImporter.Import(fx.Path, "Лист1", LinearCutColumns.Definitions);
        try
        {
            using var conn = new SqliteConnection($"Data Source={db};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, name, length FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-1", rdr["article"]);
            Assert.Equal("Название", rdr["name"]);
            Assert.Equal(7.0, (double)rdr["length"]);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(db);
        }
    }

    [Fact]
    public void SparseRow_MissingCell_IsNull()
    {
        // Пропущенная ячейка в середине строки -> NULL, а не соседние данные.
        var sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <sheetData>
                <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c><c r="C1" t="s"><v>2</v></c></row>
                <row r="2"><c r="A2" t="s"><v>3</v></c><c r="C2"><v>8</v></c></row>
              </sheetData>
            </worksheet>
            """;
        var sst = """
            <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <si><t>Артикул</t></si>
              <si><t>Наименование</t></si>
              <si><t>Длина</t></si>
              <si><t>ART-2</t></si>
            </sst>
            """;

        using var fx = new RawXlsx(sheet, sst);
        var db = XlsxToSqliteImporter.Import(fx.Path, "Лист1", LinearCutColumns.Definitions);
        try
        {
            using var conn = new SqliteConnection($"Data Source={db};Mode=ReadOnly");
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT article, name, length FROM data";
            using var rdr = cmd.ExecuteReader();
            Assert.True(rdr.Read());
            Assert.Equal("ART-2", rdr["article"]);
            Assert.Equal(DBNull.Value, rdr["name"]);
            Assert.Equal(8.0, (double)rdr["length"]);
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(db);
        }
    }

    private sealed class RawXlsx : IDisposable
    {
        public string Path { get; }

        public RawXlsx(string sheetXml, string sharedStringsXml = null)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"raw_{Guid.NewGuid():N}.xlsx");
            using var fs = new FileStream(Path, FileMode.CreateNew);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
            WriteEntry(zip, "[Content_Types].xml", ContentTypes);
            WriteEntry(zip, "_rels/.rels", RootRels);
            WriteEntry(zip, "xl/workbook.xml", Workbook);
            WriteEntry(zip, "xl/_rels/workbook.xml.rels", WorkbookRels);
            if (sharedStringsXml != null)
                WriteEntry(zip, "xl/sharedStrings.xml", sharedStringsXml);
            WriteEntry(zip, "xl/worksheets/sheet1.xml", sheetXml);
        }

        private static void WriteEntry(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name);
            using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            sw.Write(content);
        }

        private const string ContentTypes = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
            </Types>
            """;

        private const string RootRels = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """;

        private const string Workbook = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>
                <sheet name="Лист1" sheetId="1" r:id="rId1"/>
              </sheets>
            </workbook>
            """;

        private const string WorkbookRels = """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
            </Relationships>
            """;

        public void Dispose()
        {
            if (File.Exists(Path)) File.Delete(Path);
        }
    }
}
