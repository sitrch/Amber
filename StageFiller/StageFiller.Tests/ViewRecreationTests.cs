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

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
