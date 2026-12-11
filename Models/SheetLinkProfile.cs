using System;
using System.Collections.Generic;

namespace SheetLink.Models;

/// <summary>
///     Represents a saved user profile containing category, parameter, scope, and option configurations.
/// </summary>
public class SheetLinkProfile
{
    public string Name { get; set; } = string.Empty;
    public string Tab { get; set; } = "Model Categories";
    public string Scope { get; set; } = "Whole Model";
    public List<string> SelectedCategories { get; set; } = new();
    public List<string> SelectedParameters { get; set; } = new();
    public bool IncludeLinkedFiles { get; set; }
    public DateTime LastSaved { get; set; } = DateTime.Now;
}
