using System;
using System.Data;
using System.IO;
using Amber.Shared.Services;
using Microsoft.Data.Sqlite;
using StageFiller.Config;
using Xunit;

namespace StageFiller.Tests;

/// <summary>
/// Внешний .sqlite может содержать view `data`, созданный другим инструментом
/// (LinearCut) — там колонка количества называется «Всего», а не `total`.
/// Проверяем: HasRequiredColumns ловит несовместимость, EnsureDataView(recreate)
/// пересоздаёт view с именованием StageColumns, и RuleFilter.Execute снова работает.
/// </summary>
public class ViewRecreationTests
{
    [Fact]
    public void EnsureDataView_ReplacesForeignViewMissingTotal_WithStageColumnsSchema()
    {
        var db = Path.Combine(Path.GetTempPath(), $"amber_view_{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var conn = new SqliteConnection($"Data Source={db}"))
            {
                conn.Open();
                Exec(conn, """
                    CREATE TABLE "Спецификации" (
                        "Группа" TEXT, "Плоскость" TEXT, "Этаж" INTEGER, "Стойка" INTEGER,
                        "Размещение" TEXT, "Набор" TEXT, "Артикул" TEXT, "Наименование" TEXT,
                        "Всего" REAL, "Код заказа" TEXT, "Отгрузка" TEXT
                    );
                    """);
                Exec(conn, """
                    INSERT INTO "Спецификации" VALUES
                    ('G1','П-1',1,1,'Р-1','Н-1','ART-1','Товар 1',10.0,'Z-1','О-1'),
                    ('G1','П-1',1,1,'Р-1','Н-1','ART-1','Товар 1',5.0,'Z-1','О-1');
                    """);
                // чужой view (LinearCut): колонка количества — «Всего», а не `total`
                Exec(conn, """
                    CREATE VIEW data AS
                    SELECT "Группа" AS "Группа", "Плоскость" AS plane, "Всего" AS "Всего",
                           "Код заказа" AS code, "Артикул" AS article, "Наименование" AS name
                    FROM "Спецификации";
                    """);
            }

            Assert.False(XlsxToSqliteImporter.HasRequiredColumns(db, StageColumns.Definitions));

            XlsxToSqliteImporter.EnsureDataView(db, StageColumns.Definitions, "Спецификации", recreate: true);

            Assert.True(XlsxToSqliteImporter.HasRequiredColumns(db, StageColumns.Definitions));

            var dt = RuleFilter.Execute(db, new());
            Assert.Single(dt.Rows);
            Assert.Equal("ART-1", dt.Rows[0]["Артикул"]);
            Assert.Equal(15.0, (double)dt.Rows[0]["Всего"]); // 10 + 5 = SUM(total)
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(db);
        }
    }

    [Fact]
    public void EnsureDataView_TrimsTextColumns_LeadingAndTrailingSpaces()
    {
        // Регрессия: внешняя .sqlite не проходит через Trim импортёра — view тримит текстовые
        // колонки (ведущие и хвостовые пробелы). Иначе «F50.0703» и «  F50.0703 » дали бы две
        // строки в GROUP BY article, а фильтр по группе «Комплектующие» терял бы «Комплектующие ».
        var db = Path.Combine(Path.GetTempPath(), $"amber_ext_{Guid.NewGuid():N}.sqlite");
        try
        {
            using (var conn = new SqliteConnection($"Data Source={db}"))
            {
                conn.Open();
                Exec(conn, """
                    CREATE TABLE "Спецификации" (
                        "Плоскость" TEXT, "Этаж" INTEGER, "Стойка" INTEGER,
                        "Размещение" TEXT, "Набор" TEXT, "Артикул" TEXT, "Наименование" TEXT,
                        "Всего" REAL, "Код заказа" TEXT, "Отгрузка" TEXT, "Группа" TEXT
                    );
                    """);
                Exec(conn, """
                    INSERT INTO "Спецификации" VALUES
                    ('П-1',1,1,'Р-1','Н-1','F50.0703 ','Товар 1',10.0,'Z-1','О-1','Комплектующие'),
                    ('П-1',1,1,'Р-1','Н-1','  F50.0703','Товар 1',20.0,'Z-1','О-1','Комплектующие ');
                    """);
            }

            XlsxToSqliteImporter.EnsureDataView(db, StageColumns.Definitions, "Спецификации");

            var dt = RuleFilter.Execute(db, new(),
                groupColumn: "Группа", groupFilters: new List<string> { "Комплектующие" });
            Assert.Single(dt.Rows); // один артикул, а не два (пробелы оттримлены)
            Assert.Equal("F50.0703", dt.Rows[0]["Артикул"]);
            Assert.Equal(30.0, (double)dt.Rows[0]["Всего"]); // 10 + 20 = SUM(total)
        }
        finally
        {
            XlsxToSqliteImporter.CleanupDb(db);
        }
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
