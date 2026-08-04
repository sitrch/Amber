using Amber.Shared.Models;

namespace Amber.Shared.Config;

// ponytail: объединённый реестр всех колонок обоих приложений (StageFiller + LinearCut).
public static class AllColumns
{
    public static readonly IReadOnlyDictionary<string, ColumnDef> BySqlName =
        new Dictionary<string, ColumnDef>(StringComparer.Ordinal)
        {
            ["plane"] = new("Плоскость", "plane", "TEXT"),
            ["floor"] = new("Этаж", "floor", "INTEGER"),
            ["rack"] = new("Стойка", "rack", "INTEGER"),
            ["placement"] = new("Размещение", "placement", "TEXT"),
            ["set_name"] = new("Набор", "set_name", "TEXT"),
            ["article"] = new("Артикул", "article", "TEXT"),
            ["name"] = new("Наименование", "name", "TEXT"),
            ["total"] = new("Всего", "total", "REAL"),
            ["length"] = new("Длина", "length", "REAL"),
            ["qty"] = new("Количество", "qty", "REAL"),
            ["left_angle"] = new("Левый угол", "left_angle", "TEXT"),
            ["right_angle"] = new("Правый угол", "right_angle", "TEXT"),
            ["color"] = new("Цвет", "color", "TEXT"),
            ["code"] = new("Код заказа", "code", "TEXT", Required: false),
            ["shipment"] = new("Отгрузка", "shipment", "TEXT", Required: false),
        };

    public static readonly IReadOnlyDictionary<string, ColumnDef> ByHeader =
        new Dictionary<string, ColumnDef>(StringComparer.Ordinal)
        {
            ["Плоскость"] = new("Плоскость", "plane", "TEXT"),
            ["Этаж"] = new("Этаж", "floor", "INTEGER"),
            ["Стойка"] = new("Стойка", "rack", "INTEGER"),
            ["Размещение"] = new("Размещение", "placement", "TEXT"),
            ["Набор"] = new("Набор", "set_name", "TEXT"),
            ["Артикул"] = new("Артикул", "article", "TEXT"),
            ["Наименование"] = new("Наименование", "name", "TEXT"),
            ["Всего"] = new("Всего", "total", "REAL"),
            ["Длина"] = new("Длина", "length", "REAL"),
            ["Количество"] = new("Количество", "qty", "REAL"),
            ["Левый угол"] = new("Левый угол", "left_angle", "TEXT"),
            ["Правый угол"] = new("Правый угол", "right_angle", "TEXT"),
            ["Цвет"] = new("Цвет", "color", "TEXT"),
            ["Код заказа"] = new("Код заказа", "code", "TEXT", Required: false),
            ["Отгрузка"] = new("Отгрузка", "shipment", "TEXT", Required: false),
        };
}
