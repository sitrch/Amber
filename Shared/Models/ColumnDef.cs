namespace Amber.Shared.Models;

public sealed record ColumnDef(string Header, string SqlName, string SqlType, bool Required = true);
