using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using SheetLink.Models;

namespace SheetLink.Services.Revit;

/// <summary>
///     Queries real Revit model and annotation categories from a Revit document.
/// </summary>
public static class CategoryProvider
{
    private static readonly Dictionary<string, List<CategoryModel>> _categoryCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///     Clears the category cache. Call when switching documents or reloading.
    /// </summary>
    public static void ClearCache()
    {
        _categoryCache.Clear();
    }

    private static string GetDocKey(Document doc)
    {
        return !string.IsNullOrWhiteSpace(doc.PathName)
            ? doc.PathName
            : $"{doc.Title}_{doc.GetHashCode()}";
    }

    public static readonly Dictionary<string, string> KnownCategoryBicNames = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Abutments", "OST_BridgeAbutments" },
        { "Air Systems", "OST_MEPAnalyticalAirLoop" },
        { "Bearings", "OST_BridgeBearings" },
        { "Bridge Cables", "OST_BridgeCables" },
        { "Bridge Decks", "OST_BridgeDecks" },
        { "Bridge Framing", "OST_BridgeFraming" },
        { "Data Exchanges", "OST_DataExchanges" },
        { "Electrical Analytical Bus", "OST_MEPAnalyticalBus" },
        { "Electrical Analytical Load Set", "OST_ElectricalLoadSet" },
        { "Electrical Analytical Power Source", "OST_ElectricalPowerSource" },
        { "Electrical Analytical Transfer Switch", "OST_MEPAnalyticalTransferSwitch" },
        { "Electrical Analytical transformer", "OST_ElectricalAnalyticalTransformer" },
        { "Expansion Joints", "OST_ExpansionJoints" },
        { "Mechanical Control Devices", "OST_MechanicalControlDevices" },
        { "MEP Fabrication Ductwork Stiffeners", "OST_FabricationDuctworkStiffeners" },
        { "Plumbing Equipment", "OST_PlumbingEquipment" },
        { "Structural Tendons", "OST_StructuralTendons" },
        { "Temporary Structures", "OST_TemporaryStructure" },
        { "Vibration Management", "OST_VibrationManagement" },
        { "Water loops", "OST_MEPAnalyticalWaterLoop" },
        { "Zone Equipment", "OST_ZoneEquipment" }
    };

    public static BuiltInCategory GetKnownBic(string categoryName)
    {
        if (KnownCategoryBicNames.TryGetValue(categoryName, out var bicName))
        {
            if (Enum.TryParse<BuiltInCategory>(bicName, out var bic))
                return bic;
        }
        return BuiltInCategory.INVALID;
    }

    public static List<CategoryModel> GetModelCategories(Document? doc, string scope = "Whole Model")
    {
        var result = new List<CategoryModel>();
        if (doc == null) return result;

        string cacheKey = $"Model_{GetDocKey(doc)}_{scope}";
        if (_categoryCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.Select(c => new CategoryModel
            {
                Name = c.Name,
                Discipline = c.Discipline,
                ElementCount = c.ElementCount,
                CategoryId = c.CategoryId,
                BuiltInCategory = c.BuiltInCategory,
                IsSelected = false
            }).ToList();
        }

        try
        {
            var categories = doc.Settings.Categories;
            foreach (Category cat in categories)
            {
                if (cat.CategoryType != CategoryType.Model) continue;
                if (cat.Parent != null) continue; // Only top-level model categories
                if (string.IsNullOrWhiteSpace(cat.Name)) continue;

                int count = GetElementCount(doc, cat.Id, scope);
                result.Add(new CategoryModel
                {
                    Name = cat.Name,
                    Discipline = GetDiscipline(cat),
                    ElementCount = count,
                    CategoryId = cat.Id,
                    BuiltInCategory = GetCategoryBic(cat),
                    IsSelected = false
                });
            }

            // Ensure known categories (such as Infrastructure, Bridge, Analytical, Equipment) are present
            foreach (var kvp in KnownCategoryBicNames)
            {
                if (result.Any(c => c.Name.Equals(kvp.Key, StringComparison.OrdinalIgnoreCase))) continue;
                var bic = GetKnownBic(kvp.Key);
                if (bic == BuiltInCategory.INVALID) continue;
                try
                {
                    var cat = Category.GetCategory(doc, bic);
                    if (cat != null && !string.IsNullOrWhiteSpace(cat.Name))
                    {
                        int count = GetElementCount(doc, cat.Id, scope);
                        result.Add(new CategoryModel
                        {
                            Name = kvp.Key,
                            Discipline = GetDiscipline(cat),
                            ElementCount = count,
                            CategoryId = cat.Id,
                            BuiltInCategory = bic,
                            IsSelected = false
                        });
                    }
                }
                catch { }
            }

            var sorted = result.OrderBy(c => c.Name).ToList();
            _categoryCache[cacheKey] = sorted;
            return sorted;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving model categories: {ex.Message}");
            return result;
        }
    }

    /// <summary>
    ///     Fast version that skips per-category element counts. Used during startup for speed.
    /// </summary>
    public static List<CategoryModel> GetModelCategoriesLight(Document? doc)
    {
        var result = new List<CategoryModel>();
        if (doc == null) return result;

        string cacheKey = $"ModelLight_{GetDocKey(doc)}";
        if (_categoryCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.Select(c => new CategoryModel
            {
                Name = c.Name,
                Discipline = c.Discipline,
                ElementCount = 0,
                CategoryId = c.CategoryId,
                BuiltInCategory = c.BuiltInCategory,
                IsSelected = false
            }).ToList();
        }

        try
        {
            var categories = doc.Settings.Categories;
            foreach (Category cat in categories)
            {
                if (cat.CategoryType != CategoryType.Model) continue;
                if (cat.Parent != null) continue; // Only top-level model categories
                if (string.IsNullOrWhiteSpace(cat.Name)) continue;

                result.Add(new CategoryModel
                {
                    Name = cat.Name,
                    Discipline = GetDiscipline(cat),
                    ElementCount = 0,
                    CategoryId = cat.Id,
                    BuiltInCategory = GetCategoryBic(cat),
                    IsSelected = false
                });
            }

            // Ensure known categories (such as Infrastructure, Bridge, Analytical, Equipment) are present
            foreach (var kvp in KnownCategoryBicNames)
            {
                if (result.Any(c => c.Name.Equals(kvp.Key, StringComparison.OrdinalIgnoreCase))) continue;
                var bic = GetKnownBic(kvp.Key);
                if (bic == BuiltInCategory.INVALID) continue;
                try
                {
                    var cat = Category.GetCategory(doc, bic);
                    if (cat != null && !string.IsNullOrWhiteSpace(cat.Name))
                    {
                        result.Add(new CategoryModel
                        {
                            Name = kvp.Key,
                            Discipline = GetDiscipline(cat),
                            ElementCount = 0,
                            CategoryId = cat.Id,
                            BuiltInCategory = bic,
                            IsSelected = false
                        });
                    }
                }
                catch { }
            }

            var sorted = result.OrderBy(c => c.Name).ToList();
            _categoryCache[cacheKey] = sorted;
            return sorted;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving model categories (light): {ex.Message}");
            return result;
        }
    }

    public static List<CategoryModel> GetAnnotationCategories(Document? doc, string scope = "Whole Model")
    {
        var result = new List<CategoryModel>();
        if (doc == null) return result;

        string cacheKey = $"Anno_{GetDocKey(doc)}_{scope}";
        if (_categoryCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.Select(c => new CategoryModel
            {
                Name = c.Name,
                Discipline = c.Discipline,
                ElementCount = c.ElementCount,
                CategoryId = c.CategoryId,
                BuiltInCategory = c.BuiltInCategory,
                IsSelected = false
            }).ToList();
        }

        try
        {
            var categories = doc.Settings.Categories;
            foreach (Category cat in categories)
            {
                if (cat.CategoryType != CategoryType.Annotation) continue;
                if (string.IsNullOrWhiteSpace(cat.Name)) continue;

                int count = GetAnnotationElementCount(doc, cat.Id, scope);
                result.Add(new CategoryModel
                {
                    Name = cat.Name,
                    Discipline = GetCategoryDiscipline(cat),
                    ElementCount = count,
                    CategoryId = cat.Id,
                    BuiltInCategory = GetCategoryBic(cat),
                    IsSelected = false
                });
            }

            var sorted = result.OrderBy(c => c.Name).ToList();
            _categoryCache[cacheKey] = sorted;
            return sorted;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving annotation categories: {ex.Message}");
            return result;
        }
    }

    /// <summary>
    ///     Fast version that skips per-category element counts. Used during startup for speed.
    /// </summary>
    public static List<CategoryModel> GetAnnotationCategoriesLight(Document? doc)
    {
        var result = new List<CategoryModel>();
        if (doc == null) return result;

        string cacheKey = $"AnnoLight_{GetDocKey(doc)}";
        if (_categoryCache.TryGetValue(cacheKey, out var cached))
        {
            return cached.Select(c => new CategoryModel
            {
                Name = c.Name,
                Discipline = c.Discipline,
                ElementCount = 0,
                CategoryId = c.CategoryId,
                BuiltInCategory = c.BuiltInCategory,
                IsSelected = false
            }).ToList();
        }

        try
        {
            var categories = doc.Settings.Categories;
            foreach (Category cat in categories)
            {
                if (cat.CategoryType != CategoryType.Annotation) continue;
                if (string.IsNullOrWhiteSpace(cat.Name)) continue;

                result.Add(new CategoryModel
                {
                    Name = cat.Name,
                    Discipline = GetCategoryDiscipline(cat),
                    ElementCount = 0,
                    CategoryId = cat.Id,
                    BuiltInCategory = GetCategoryBic(cat),
                    IsSelected = false
                });
            }

            var sorted = result.OrderBy(c => c.Name).ToList();
            _categoryCache[cacheKey] = sorted;
            return sorted;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error retrieving annotation categories (light): {ex.Message}");
            return result;
        }
    }

    public static BuiltInCategory GetCategoryBic(Category cat)
    {
        if (cat == null) return BuiltInCategory.INVALID;
        try
        {
            var bic = cat.BuiltInCategory;
            if (bic != BuiltInCategory.INVALID) return bic;
        }
        catch { }
        try
        {
#if REVIT2024_OR_GREATER
            return (BuiltInCategory)cat.Id.Value;
#else
            return (BuiltInCategory)cat.Id.IntegerValue;
#endif
        }
        catch { }
        return BuiltInCategory.INVALID;
    }

    private static int GetAnnotationElementCount(Document doc, ElementId categoryId, string scope)
    {
        try
        {
            if (scope == "Active View" && doc.ActiveView != null)
            {
                return new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .OfCategoryId(categoryId)
                    .WhereElementIsNotElementType()
                    .GetElementCount();
            }

            // Whole Model: check views for view-specific annotation elements
            int directCount = new FilteredElementCollector(doc)
                .OfCategoryId(categoryId)
                .WhereElementIsNotElementType()
                .GetElementCount();

            if (directCount > 0) return directCount;

            // Fast fallback: check active view if available, or sample first few printable views
            if (doc.ActiveView != null && !doc.ActiveView.IsTemplate)
            {
                int activeViewCount = new FilteredElementCollector(doc, doc.ActiveView.Id)
                    .OfCategoryId(categoryId)
                    .WhereElementIsNotElementType()
                    .GetElementCount();
                if (activeViewCount > 0) return activeViewCount;
            }

            return 0;
        }
        catch
        {
            return 0;
        }
    }

    public static int GetElementCount(Document doc, ElementId categoryId, string scope)
    {
        try
        {
            FilteredElementCollector collector;
            if (scope == "Active View" && doc.ActiveView != null)
            {
                collector = new FilteredElementCollector(doc, doc.ActiveView.Id);
            }
            else
            {
                collector = new FilteredElementCollector(doc);
            }

            return collector
                .OfCategoryId(categoryId)
                .WhereElementIsNotElementType()
                .GetElementCount();
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    ///     Centralized discipline resolution for Model Categories, Annotation Categories, and Elements.
    ///     Prefers Revit BuiltInCategory identity where available, falling back to name classification.
    /// </summary>
    public static string GetCategoryDiscipline(Category cat)
    {
        if (cat == null) return "Architecture";

        try
        {
            BuiltInCategory bic = BuiltInCategory.INVALID;
            try
            {
                bic = cat.BuiltInCategory;
            }
            catch
            {
                // In case property is inaccessible or throws
            }

            if (bic == BuiltInCategory.INVALID)
            {
                try
                {
#if REVIT2024_OR_GREATER
                    bic = (BuiltInCategory)cat.Id.Value;
#else
                    bic = (BuiltInCategory)cat.Id.IntegerValue;
#endif
                }
                catch
                {
                    // Ignore
                }
            }

            if (bic != BuiltInCategory.INVALID)
            {
                string disc = GetDisciplineFromBuiltInCategory(bic);
                if (!string.IsNullOrEmpty(disc)) return disc;
            }

            return GetDisciplineFromName(cat.Name);
        }
        catch
        {
            return "Architecture";
        }
    }

    public static string GetDisciplineFromBuiltInCategory(BuiltInCategory bic)
    {
        switch (bic)
        {
            // === MECHANICAL ===
            case BuiltInCategory.OST_DuctCurves:
            case BuiltInCategory.OST_DuctFitting:
            case BuiltInCategory.OST_DuctAccessory:
            case BuiltInCategory.OST_DuctTerminal:
            case BuiltInCategory.OST_DuctSystem:
            case BuiltInCategory.OST_MechanicalEquipment:
            case BuiltInCategory.OST_MechanicalEquipmentSet:
            case BuiltInCategory.OST_FlexDuctCurves:
            case BuiltInCategory.OST_DuctInsulations:
            case BuiltInCategory.OST_DuctLinings:
            case BuiltInCategory.OST_DuctCurvesDrop:
            case BuiltInCategory.OST_FabricationDuctwork:
            case BuiltInCategory.OST_FabricationHangers:
            case BuiltInCategory.OST_FabricationDuctworkStiffeners:
            case BuiltInCategory.OST_HVAC_Zones:
            case BuiltInCategory.OST_DuctTags:
            case BuiltInCategory.OST_DuctFittingTags:
            case BuiltInCategory.OST_DuctAccessoryTags:
            case BuiltInCategory.OST_DuctTerminalTags:
            case BuiltInCategory.OST_MechanicalEquipmentTags:
            case BuiltInCategory.OST_MechanicalEquipmentSetTags:
            case BuiltInCategory.OST_FlexDuctTags:
            case BuiltInCategory.OST_DuctInsulationsTags:
            case BuiltInCategory.OST_FabricationDuctworkTags:
            case BuiltInCategory.OST_FabricationDuctworkStiffenerTags:
            case BuiltInCategory.OST_FabricationHangerTags:
                return "Mechanical";

            // === ELECTRICAL ===
            case BuiltInCategory.OST_ElectricalEquipment:
            case BuiltInCategory.OST_ElectricalFixtures:
            case BuiltInCategory.OST_LightingFixtures:
            case BuiltInCategory.OST_LightingDevices:
            case BuiltInCategory.OST_CableTray:
            case BuiltInCategory.OST_CableTrayFitting:
            case BuiltInCategory.OST_CableTrayRun:
            case BuiltInCategory.OST_Conduit:
            case BuiltInCategory.OST_ConduitFitting:
            case BuiltInCategory.OST_ConduitRun:
            case BuiltInCategory.OST_ElectricalCircuit:
            case BuiltInCategory.OST_CommunicationDevices:
            case BuiltInCategory.OST_DataDevices:
            case BuiltInCategory.OST_FireAlarmDevices:
            case BuiltInCategory.OST_SecurityDevices:
            case BuiltInCategory.OST_TelephoneDevices:
            case BuiltInCategory.OST_NurseCallDevices:
            case BuiltInCategory.OST_AudioVisualDevices:
            case BuiltInCategory.OST_Wire:
            case BuiltInCategory.OST_ElectricalEquipmentTags:
            case BuiltInCategory.OST_ElectricalFixtureTags:
            case BuiltInCategory.OST_LightingFixtureTags:
            case BuiltInCategory.OST_LightingDeviceTags:
            case BuiltInCategory.OST_CableTrayTags:
            case BuiltInCategory.OST_CableTrayFittingTags:
            case BuiltInCategory.OST_ConduitTags:
            case BuiltInCategory.OST_ConduitFittingTags:
            case BuiltInCategory.OST_ElectricalCircuitTags:
            case BuiltInCategory.OST_CommunicationDeviceTags:
            case BuiltInCategory.OST_DataDeviceTags:
            case BuiltInCategory.OST_FireAlarmDeviceTags:
            case BuiltInCategory.OST_SecurityDeviceTags:
            case BuiltInCategory.OST_TelephoneDeviceTags:
            case BuiltInCategory.OST_NurseCallDeviceTags:
            case BuiltInCategory.OST_AudioVisualDeviceTags:
            case BuiltInCategory.OST_WireTags:
                return "Electrical";

            // === PLUMBING ===
            case BuiltInCategory.OST_PipeCurves:
            case BuiltInCategory.OST_PipeFitting:
            case BuiltInCategory.OST_PipeAccessory:
            case BuiltInCategory.OST_PlumbingFixtures:
            case BuiltInCategory.OST_PlumbingEquipment:
            case BuiltInCategory.OST_PipingSystem:
            case BuiltInCategory.OST_FlexPipeCurves:
            case BuiltInCategory.OST_PipeInsulations:
            case BuiltInCategory.OST_Sprinklers:
            case BuiltInCategory.OST_FabricationPipework:
            case BuiltInCategory.OST_PipeTags:
            case BuiltInCategory.OST_PipeFittingTags:
            case BuiltInCategory.OST_PipeAccessoryTags:
            case BuiltInCategory.OST_PlumbingFixtureTags:
            case BuiltInCategory.OST_PlumbingEquipmentTags:
            case BuiltInCategory.OST_FlexPipeTags:
            case BuiltInCategory.OST_SprinklerTags:
            case BuiltInCategory.OST_PipeInsulationsTags:
            case BuiltInCategory.OST_FabricationPipeworkTags:
                return "Plumbing";

            // === STRUCTURE ===
            case BuiltInCategory.OST_StructuralFraming:
            case BuiltInCategory.OST_StructuralColumns:
            case BuiltInCategory.OST_StructuralFoundation:
            case BuiltInCategory.OST_StructuralFramingSystem:
            case BuiltInCategory.OST_StructuralTruss:
            case BuiltInCategory.OST_StructuralStiffener:
            case BuiltInCategory.OST_StructConnections:
            case BuiltInCategory.OST_StructConnectionTags:
            case BuiltInCategory.OST_Rebar:
            case BuiltInCategory.OST_FabricReinforcement:
            case BuiltInCategory.OST_AreaRein:
            case BuiltInCategory.OST_PathRein:
            case BuiltInCategory.OST_Coupler:
            case BuiltInCategory.OST_CouplerTags:
            case BuiltInCategory.OST_StructuralTendons:
            case BuiltInCategory.OST_StructuralFramingTags:
            case BuiltInCategory.OST_StructuralColumnTags:
            case BuiltInCategory.OST_StructuralFoundationTags:
            case BuiltInCategory.OST_StructuralStiffenerTags:
            case BuiltInCategory.OST_TrussTags:
            case BuiltInCategory.OST_RebarTags:
            case BuiltInCategory.OST_FabricReinforcementTags:
            case BuiltInCategory.OST_AreaReinTags:
            case BuiltInCategory.OST_PathReinTags:
            case BuiltInCategory.OST_InternalAreaLoadTags:
            case BuiltInCategory.OST_InternalLineLoadTags:
            case BuiltInCategory.OST_InternalPointLoadTags:
            case BuiltInCategory.OST_BoundaryConditions:
                return "Structure";

            // === ARCHITECTURE ===
            case BuiltInCategory.OST_Walls:
            case BuiltInCategory.OST_Doors:
            case BuiltInCategory.OST_Windows:
            case BuiltInCategory.OST_Floors:
            case BuiltInCategory.OST_Ceilings:
            case BuiltInCategory.OST_Roofs:
            case BuiltInCategory.OST_Rooms:
            case BuiltInCategory.OST_Furniture:
            case BuiltInCategory.OST_FurnitureSystems:
            case BuiltInCategory.OST_GenericModel:
            case BuiltInCategory.OST_Stairs:
            case BuiltInCategory.OST_Ramps:
            case BuiltInCategory.OST_Railings:
            case BuiltInCategory.OST_StairsRailing:
            case BuiltInCategory.OST_StairsRailingBaluster:
            case BuiltInCategory.OST_StairsLandings:
            case BuiltInCategory.OST_StairsRuns:
            case BuiltInCategory.OST_StairsSupports:
            case BuiltInCategory.OST_CurtainWallPanels:
            case BuiltInCategory.OST_CurtainWallMullions:
            case BuiltInCategory.OST_Columns:
            case BuiltInCategory.OST_SpecialityEquipment:
            case BuiltInCategory.OST_Casework:
            case BuiltInCategory.OST_Planting:
            case BuiltInCategory.OST_Site:
            case BuiltInCategory.OST_Topography:
            case BuiltInCategory.OST_Entourage:
            case BuiltInCategory.OST_ShaftOpening:
            case BuiltInCategory.OST_Fascia:
            case BuiltInCategory.OST_Gutter:
            case BuiltInCategory.OST_EdgeSlab:
            case BuiltInCategory.OST_RoofSoffit:
            case BuiltInCategory.OST_Areas:
            case BuiltInCategory.OST_Mass:
            case BuiltInCategory.OST_DoorTags:
            case BuiltInCategory.OST_WindowTags:
            case BuiltInCategory.OST_RoomTags:
            case BuiltInCategory.OST_AreaTags:
            case BuiltInCategory.OST_MaterialTags:
            case BuiltInCategory.OST_GenericAnnotation:
            case BuiltInCategory.OST_GenericModelTags:
            case BuiltInCategory.OST_DetailComponents:
            case BuiltInCategory.OST_DetailComponentTags:
            case BuiltInCategory.OST_TextNotes:
            case BuiltInCategory.OST_Dimensions:
            case BuiltInCategory.OST_WallTags:
            case BuiltInCategory.OST_FloorTags:
            case BuiltInCategory.OST_CeilingTags:
            case BuiltInCategory.OST_RoofTags:
            case BuiltInCategory.OST_StairsTags:
            case BuiltInCategory.OST_StairsRailingTags:
            case BuiltInCategory.OST_RailingSystemTags:
            case BuiltInCategory.OST_FurnitureTags:
            case BuiltInCategory.OST_FurnitureSystemTags:
            case BuiltInCategory.OST_CaseworkTags:
            case BuiltInCategory.OST_CurtainWallPanelTags:
            case BuiltInCategory.OST_SpecialityEquipmentTags:
            case BuiltInCategory.OST_SpotElevations:
            case BuiltInCategory.OST_SpotCoordinates:
            case BuiltInCategory.OST_SpotSlopes:
            case BuiltInCategory.OST_RevisionClouds:
            case BuiltInCategory.OST_RevisionCloudTags:
            case BuiltInCategory.OST_Grids:
            case BuiltInCategory.OST_GridChains:
            case BuiltInCategory.OST_Levels:
            case BuiltInCategory.OST_Sections:
            case BuiltInCategory.OST_Callouts:
            case BuiltInCategory.OST_Elev:
            case BuiltInCategory.OST_TitleBlocks:
            case BuiltInCategory.OST_Viewports:
            case BuiltInCategory.OST_MultiCategoryTags:
            case BuiltInCategory.OST_KeynoteTags:
                return "Architecture";

            default:
                return string.Empty;
        }
    }

    public static string GetDisciplineFromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Architecture";

        var n = name.ToLowerInvariant();

        // 1. Mechanical
        if (n.Contains("duct") || n.Contains("air terminal") || n.Contains("mechanical") ||
            n.Contains("hvac") || n.Contains("diffuser") || n.Contains("damper") ||
            n.Contains("air handler") || n.Contains("chiller") || n.Contains("air system") ||
            n.Contains("ventilation") || n.Contains("cooling") || n.Contains("heating"))
        {
            return "Mechanical";
        }

        // 2. Electrical
        if (n.Contains("cable tray") || n.Contains("conduit") || n.Contains("electrical") ||
            n.Contains("lighting") || n.Contains("light fixture") || n.Contains("wire") ||
            n.Contains("circuit") || n.Contains("fire alarm") || n.Contains("communication") ||
            n.Contains("security device") || n.Contains("security") || n.Contains("data device") ||
            n.Contains("audio visual") || n.Contains("av device") || n.Contains("nurse call") ||
            n.Contains("telephone") || n.Contains("switchboard") || n.Contains("panelboard"))
        {
            return "Electrical";
        }

        // 3. Plumbing
        if (n.Contains("pipe") || n.Contains("piping") || n.Contains("plumbing") ||
            n.Contains("sprinkler") || n.Contains("drainage") || n.Contains("sewer") ||
            n.Contains("water supply") || n.Contains("hydronic"))
        {
            return "Plumbing";
        }

        // 4. Structure
        if (n.Contains("structural") || n.Contains("framing") || n.Contains("foundation") ||
            n.Contains("truss") || n.Contains("rebar") || n.Contains("reinforcement") ||
            n.Contains("stiffener") || n.Contains("tendon") || n.Contains("connection") ||
            n.Contains("coupler") || n.Contains("bearing") || n.Contains("abutment") ||
            n.Contains("pier") || n.Contains("pile"))
        {
            return "Structure";
        }

        // 5. Architecture (default)
        return "Architecture";
    }

    private static string GetDiscipline(Category cat) => GetCategoryDiscipline(cat);
}
