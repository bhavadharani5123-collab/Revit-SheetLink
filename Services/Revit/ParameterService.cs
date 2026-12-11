using System;
using System.Collections.Generic;
using System.Linq;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Provides domain parameters based on selected categories, elements, schedules, and spatial items.
/// </summary>
public static class ParameterService
{
    private static readonly List<ParameterModel> MasterModelParams = new()
    {
        // Common
        new() { Name = "Comments", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Mark", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Family and Type", ParameterType = "Type", IsInstance = false, IsType = true, IsReadOnly = true },
        new() { Name = "Type Comments", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Type Mark", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Description", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Manufacturer", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Model", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Cost", ParameterType = "Currency", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Phase Created", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Phase Demolished", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Workset", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },

        // Dimensional & Physical
        new() { Name = "Level", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Width", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Height", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Length", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Thickness", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Area", ParameterType = "Area", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Volume", ParameterType = "Volume", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Perimeter", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Base Constraint", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Top Constraint", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Unconnected Height", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Head Height", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Sill Height", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Fire Rating", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Structural", ParameterType = "YesNo", IsInstance = true, IsType = false, IsReadOnly = false },

        // Finishes & Materials
        new() { Name = "Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Base Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Ceiling Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Wall Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Floor Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },

        // MEP Parameters
        new() { Name = "System Type", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "System Name", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Flow", ParameterType = "Flow", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Velocity", ParameterType = "Velocity", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Friction", ParameterType = "Friction", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Size", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Diameter", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Slope", ParameterType = "Slope", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Fluid Temperature", ParameterType = "Temperature", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Fluid Type", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Capacity", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Operating Weight", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },

        // Electrical & Analytical Parameters
        new() { Name = "Voltage", ParameterType = "ElectricalPotential", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Apparent Power", ParameterType = "Power", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "True Power", ParameterType = "Power", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Power Factor", ParameterType = "Number", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Load Classification", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Material", ParameterType = "Material", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Offset", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false }
    };

    private static readonly List<ParameterModel> MasterAnnotationParams = new()
    {
        new() { Name = "Family and Type", ParameterType = "Type", IsInstance = false, IsType = true, IsReadOnly = true },
        new() { Name = "Type Mark", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Type Comments", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Host Mark", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Tag Orientation", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Leader Line", ParameterType = "YesNo", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Leader Arrowhead", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Text", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Font", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Text Size", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Bold", ParameterType = "YesNo", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Italic", ParameterType = "YesNo", IsInstance = false, IsType = true, IsReadOnly = false },
        new() { Name = "Horizontal Alignment", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Dimension String Type", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = true },
        new() { Name = "Value", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Prefix", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Suffix", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Sheet Number", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Sheet Name", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Drawn By", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Checked By", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false }
    };

    private static readonly List<ParameterModel> MasterSpatialParams = new()
    {
        // Spatial tab strictly allows Instance and Read-Only parameters (no Type parameters)
        new() { Name = "Number", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Name", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Department", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Occupancy", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Comments", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Level", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Phase", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Base Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Ceiling Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Wall Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Floor Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false },
        new() { Name = "Area", ParameterType = "Area", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Perimeter", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Volume", ParameterType = "Volume", IsInstance = true, IsType = false, IsReadOnly = true },
        new() { Name = "Unbounded Height", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = true }
    };

    public static List<ParameterModel> GetParametersForModelCategories(IEnumerable<string> categories)
    {
        var catList = categories?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList() ?? new List<string>();
        if (!catList.Any())
        {
            // If none selected, show master pool so user can explore
            return MasterModelParams.Select(CloneParam).ToList();
        }

        var results = new List<ParameterModel>();
        // Always include universal identification parameters
        results.AddRange(MasterModelParams.Where(p => p.Name is "Comments" or "Mark" or "Family and Type" or "Phase Created" or "Level"));

        foreach (var cat in catList)
        {
            if (cat.Contains("Wall", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "Base Constraint");
                AddIfNotExists(results, "Top Constraint");
                AddIfNotExists(results, "Unconnected Height");
                AddIfNotExists(results, "Length");
                AddIfNotExists(results, "Width");
                AddIfNotExists(results, "Area");
                AddIfNotExists(results, "Volume");
                AddIfNotExists(results, "Fire Rating");
                AddIfNotExists(results, "Structural");
                AddIfNotExists(results, "Wall Finish");
            }
            else if (cat.Contains("Door", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "Width");
                AddIfNotExists(results, "Height");
                AddIfNotExists(results, "Thickness");
                AddIfNotExists(results, "Head Height");
                AddIfNotExists(results, "Sill Height");
                AddIfNotExists(results, "Fire Rating");
                AddIfNotExists(results, "Finish");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Cost");
            }
            else if (cat.Contains("Window", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "Width");
                AddIfNotExists(results, "Height");
                AddIfNotExists(results, "Head Height");
                AddIfNotExists(results, "Sill Height");
                AddIfNotExists(results, "Fire Rating");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Cost");
            }
            else if (cat.Contains("Duct", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Air System", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Fabrication Ductwork Stiffener", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Mechanical Control", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Zone Equipment", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Vibration", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "System Type");
                AddIfNotExists(results, "System Name");
                AddIfNotExists(results, "Flow");
                AddIfNotExists(results, "Velocity");
                AddIfNotExists(results, "Friction");
                AddIfNotExists(results, "Size");
                AddIfNotExists(results, "Length");
                AddIfNotExists(results, "Width");
                AddIfNotExists(results, "Height");
                AddIfNotExists(results, "Description");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Model");
                AddIfNotExists(results, "Cost");
                AddIfNotExists(results, "Capacity");
                AddIfNotExists(results, "Operating Weight");
            }
            else if (cat.Contains("Pipe", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Plumbing", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Water loop", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "System Type");
                AddIfNotExists(results, "System Name");
                AddIfNotExists(results, "Flow");
                AddIfNotExists(results, "Diameter");
                AddIfNotExists(results, "Length");
                AddIfNotExists(results, "Slope");
                AddIfNotExists(results, "Fluid Temperature");
                AddIfNotExists(results, "Fluid Type");
                AddIfNotExists(results, "Description");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Model");
                AddIfNotExists(results, "Cost");
            }
            else if (cat.Contains("Floor", StringComparison.OrdinalIgnoreCase) || cat.Contains("Ceiling", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "Thickness");
                AddIfNotExists(results, "Perimeter");
                AddIfNotExists(results, "Area");
                AddIfNotExists(results, "Volume");
                AddIfNotExists(results, "Floor Finish");
                AddIfNotExists(results, "Ceiling Finish");
            }
            else if (cat.Contains("Abutment", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Bearing", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Bridge", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Tendon", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Temporary Structure", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Expansion Joint", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Structural", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "Length");
                AddIfNotExists(results, "Width");
                AddIfNotExists(results, "Height");
                AddIfNotExists(results, "Thickness");
                AddIfNotExists(results, "Area");
                AddIfNotExists(results, "Volume");
                AddIfNotExists(results, "Material");
                AddIfNotExists(results, "Structural");
                AddIfNotExists(results, "Description");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Model");
                AddIfNotExists(results, "Cost");
                AddIfNotExists(results, "Type Mark");
                AddIfNotExists(results, "Type Comments");
            }
            else if (cat.Contains("Electrical Analytical", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Power Source", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Load Set", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Transfer Switch", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Transformer", StringComparison.OrdinalIgnoreCase) ||
                     cat.Contains("Data Exchange", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExists(results, "Voltage");
                AddIfNotExists(results, "Apparent Power");
                AddIfNotExists(results, "True Power");
                AddIfNotExists(results, "Power Factor");
                AddIfNotExists(results, "Load Classification");
                AddIfNotExists(results, "Description");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Model");
                AddIfNotExists(results, "Cost");
                AddIfNotExists(results, "Type Mark");
                AddIfNotExists(results, "Type Comments");
            }
            else
            {
                // General architectural / structural / equipment items
                AddIfNotExists(results, "Length");
                AddIfNotExists(results, "Width");
                AddIfNotExists(results, "Height");
                AddIfNotExists(results, "Area");
                AddIfNotExists(results, "Volume");
                AddIfNotExists(results, "Description");
                AddIfNotExists(results, "Type Mark");
                AddIfNotExists(results, "Type Comments");
                AddIfNotExists(results, "Manufacturer");
                AddIfNotExists(results, "Model");
                AddIfNotExists(results, "Cost");
            }
        }

        return results;
    }

    public static List<ParameterModel> GetParametersForAnnotationCategories(IEnumerable<string> categories)
    {
        var catList = categories?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList() ?? new List<string>();
        if (!catList.Any()) return MasterAnnotationParams.Select(CloneParam).ToList();

        var results = new List<ParameterModel>();
        results.AddRange(MasterAnnotationParams.Where(p => p.Name is "Family and Type" or "Type Comments" or "Host Mark"));

        foreach (var cat in catList)
        {
            if (cat.Contains("Tag", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExistsAnnotation(results, "Tag Orientation");
                AddIfNotExistsAnnotation(results, "Leader Line");
                AddIfNotExistsAnnotation(results, "Leader Arrowhead");
                AddIfNotExistsAnnotation(results, "Type Mark");
            }
            else if (cat.Contains("Dimension", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExistsAnnotation(results, "Dimension String Type");
                AddIfNotExistsAnnotation(results, "Value");
                AddIfNotExistsAnnotation(results, "Prefix");
                AddIfNotExistsAnnotation(results, "Suffix");
            }
            else if (cat.Contains("Text", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExistsAnnotation(results, "Text");
                AddIfNotExistsAnnotation(results, "Font");
                AddIfNotExistsAnnotation(results, "Text Size");
                AddIfNotExistsAnnotation(results, "Bold");
                AddIfNotExistsAnnotation(results, "Italic");
                AddIfNotExistsAnnotation(results, "Horizontal Alignment");
            }
            else if (cat.Contains("Title", StringComparison.OrdinalIgnoreCase) || cat.Contains("Sheet", StringComparison.OrdinalIgnoreCase))
            {
                AddIfNotExistsAnnotation(results, "Sheet Number");
                AddIfNotExistsAnnotation(results, "Sheet Name");
                AddIfNotExistsAnnotation(results, "Drawn By");
                AddIfNotExistsAnnotation(results, "Checked By");
            }
        }

        return results;
    }

    public static List<ParameterModel> GetParametersForElementCategory(string category)
    {
        if (string.IsNullOrWhiteSpace(category))
            return MasterModelParams.Select(CloneParam).ToList();
        return GetParametersForModelCategories(new[] { category });
    }

    public static List<ParameterModel> GetParametersForSchedule(string scheduleName, string category)
    {
        var results = new List<ParameterModel>();

        if (scheduleName.Contains("DOOR", StringComparison.OrdinalIgnoreCase))
        {
            results.Add(new() { Name = "Mark", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Family and Type", ParameterType = "Type", IsInstance = false, IsType = true, IsReadOnly = true });
            results.Add(new() { Name = "Width", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false });
            results.Add(new() { Name = "Height", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false });
            results.Add(new() { Name = "Frame Material", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false });
            results.Add(new() { Name = "Fire Rating", ParameterType = "Text", IsInstance = false, IsType = true, IsReadOnly = false });
            results.Add(new() { Name = "Comments", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Level", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = true });
        }
        else if (scheduleName.Contains("CEILING", StringComparison.OrdinalIgnoreCase))
        {
            results.Add(new() { Name = "Family and Type", ParameterType = "Type", IsInstance = false, IsType = true, IsReadOnly = true });
            results.Add(new() { Name = "Level", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Area", ParameterType = "Area", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Perimeter", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Ceiling Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Height Offset From Level", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false });
        }
        else if (scheduleName.Contains("ROOM", StringComparison.OrdinalIgnoreCase))
        {
            results.Add(new() { Name = "Number", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Name", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Level", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Department", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Area", ParameterType = "Area", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Floor Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Base Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Ceiling Finish", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
        }
        else if (scheduleName.Contains("WINDOW", StringComparison.OrdinalIgnoreCase))
        {
            results.Add(new() { Name = "Mark", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Family and Type", ParameterType = "Type", IsInstance = false, IsType = true, IsReadOnly = true });
            results.Add(new() { Name = "Width", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false });
            results.Add(new() { Name = "Height", ParameterType = "Length", IsInstance = false, IsType = true, IsReadOnly = false });
            results.Add(new() { Name = "Sill Height", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Comments", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
        }
        else
        {
            results.Add(new() { Name = "Mark", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Family and Type", ParameterType = "Type", IsInstance = false, IsType = true, IsReadOnly = true });
            results.Add(new() { Name = "Level", ParameterType = "ElementId", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Area", ParameterType = "Area", IsInstance = true, IsType = false, IsReadOnly = true });
            results.Add(new() { Name = "Length", ParameterType = "Length", IsInstance = true, IsType = false, IsReadOnly = false });
            results.Add(new() { Name = "Comments", ParameterType = "Text", IsInstance = true, IsType = false, IsReadOnly = false });
        }

        return results;
    }

    public static List<ParameterModel> GetParametersForSpatial(string spatialCategory)
    {
        return MasterSpatialParams.Select(CloneParam).ToList();
    }

    private static void AddIfNotExists(List<ParameterModel> list, string paramName)
    {
        if (list.Any(p => p.Name.Equals(paramName, StringComparison.OrdinalIgnoreCase))) return;
        var master = MasterModelParams.FirstOrDefault(p => p.Name.Equals(paramName, StringComparison.OrdinalIgnoreCase));
        if (master != null) list.Add(CloneParam(master));
    }

    private static void AddIfNotExistsAnnotation(List<ParameterModel> list, string paramName)
    {
        if (list.Any(p => p.Name.Equals(paramName, StringComparison.OrdinalIgnoreCase))) return;
        var master = MasterAnnotationParams.FirstOrDefault(p => p.Name.Equals(paramName, StringComparison.OrdinalIgnoreCase));
        if (master != null) list.Add(CloneParam(master));
    }

    private static ParameterModel CloneParam(ParameterModel source) => new()
    {
        Name = source.Name,
        ParameterType = source.ParameterType,
        IsInstance = source.IsInstance,
        IsType = source.IsType,
        IsReadOnly = source.IsReadOnly,
        Category = source.Category
    };
}
