using System;
using Autodesk.Revit.DB;

namespace SheetLink.Models;

/// <summary>
///     Lightweight DTO for transferring category data from Revit API context
///     to UI/background threads without holding direct Revit Element references.
/// </summary>
public class CategoryDto
{
    public string Name { get; set; } = string.Empty;
    public string Discipline { get; set; } = "<All Disciplines>";
    public int ElementCount { get; set; }
    public long CategoryIdValue { get; set; }
    public BuiltInCategory BuiltInCategory { get; set; } = BuiltInCategory.INVALID;
}
