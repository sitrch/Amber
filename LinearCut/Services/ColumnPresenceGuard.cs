using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using LinearCut.Config;

namespace LinearCut.Services
{
    // ponytail: runtime guard — таблица (sqlite или xlsx) показывает ТОЛЬКО колонки,
    // реально присутствующие в источнике. Срабатывает при регрессе (запрос без includedSql).
    public static class ColumnPresenceGuard
    {
#if DEBUG
        private const bool IsDebug = true;
#else
        private const bool IsDebug = false;
#endif

        private static string LogPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "diagnostics.log");

        /// <summary>
        /// Возвращает def-колонки, отображаемые в <paramref name="dt"/>, но отсутствующие
        /// в источнике (<paramref name="presentSql"/>). Пустой список = утверждение выполняется.
        /// <paramref name="presentSql"/> == null → ограничения нет (например, уже конвертированная БД).
        /// </summary>
        public static List<string> FindSyntheticDefColumns(DataTable dt,
            Dictionary<string, string> headerOverrides, IEnumerable<string> presentSql)
        {
            var synthetic = new List<string>();
            if (dt == null || presentSql == null) return synthetic;

            var present = new HashSet<string>(presentSql, StringComparer.Ordinal);
            var headerToSql = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var def in LinearCutColumns.Definitions)
                headerToSql[LinearCutColumns.HeaderFor(def, headerOverrides)] = def.SqlName;

            foreach (DataColumn col in dt.Columns)
            {
                // не def-колонка (сырой заголовок источника) → есть в источнике, не проверяем
                if (!headerToSql.TryGetValue(col.ColumnName, out var sql)) continue;
                if (!present.Contains(sql))
                    synthetic.Add($"{col.ColumnName} ({sql})");
            }
            return synthetic;
        }

        /// <summary>
        /// Рантайм-проверка утверждения: в DEBUG бросает исключение, в Release — пишет в лог.
        /// </summary>
        public static void AssertOnlySourceColumns(DataTable dt,
            Dictionary<string, string> headerOverrides, IEnumerable<string> presentSql, string sourceLabel)
        {
            var synthetic = FindSyntheticDefColumns(dt, headerOverrides, presentSql);
            if (synthetic.Count == 0) return;

            var msg = $"Таблица показывает колонки, отсутствующие в источнике [{sourceLabel}]: {string.Join(", ", synthetic)}";
            try { File.AppendAllText(LogPath, $"[ColumnPresenceGuard] {msg}\n"); } catch { }
            if (IsDebug)
                throw new InvalidOperationException(msg);
        }
    }
}
