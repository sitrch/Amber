using Amber.Shared.Models;

namespace StageFiller.Config;

public static class StageColumns
{
    public static readonly ColumnDef[] Definitions =
    {
        new("Плоскость",   "plane",     "TEXT"),
        new("Этаж",        "floor",     "INTEGER"),
        new("Стойка",      "rack",      "INTEGER"),
        new("Размещение",  "placement", "TEXT"),
        new("Набор",       "set_name",  "TEXT"),
        new("Артикул",     "article",   "TEXT"),
        new("Наименование","name",      "TEXT"),
        new("Всего",       "total",     "REAL"),
        new("Код заказа",  "code",      "TEXT"),
        new("Отгрузка",    "shipment",  "TEXT", Required: false),
    };
}
