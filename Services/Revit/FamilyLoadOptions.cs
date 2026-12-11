using Autodesk.Revit.DB;

namespace SheetLink.Services.Revit;

/// <summary>
///     Controls how modified families are reloaded into the Revit project document.
///     Overwrites parameter definitions while preserving existing parameter values and geometry.
/// </summary>
public class FamilyLoadOptions : IFamilyLoadOptions
{
    public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
    {
        // Preserve existing parameter values when reloading modified family
        overwriteParameterValues = false;
        return true;
    }

    public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
    {
        source = FamilySource.Family;
        overwriteParameterValues = false;
        return true;
    }
}
