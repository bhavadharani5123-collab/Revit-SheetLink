using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.Exceptions;

namespace SheetLink.Services.Revit;

/// <summary>
///     Provides worksharing checks and element checkout management before modifying elements.
/// </summary>
public static class WorksharingService
{
    public static bool EnsureElementsEditable(
        Document doc,
        ICollection<ElementId> elementIds,
        out string message)
    {
        return EnsureElementsEditable(doc, elementIds, out message, out _);
    }

    public static bool EnsureElementsEditable(
        Document doc,
        ICollection<ElementId> elementIds,
        out string message,
        out HashSet<ElementId> uneditableIds)
    {
        message = string.Empty;
        uneditableIds = new HashSet<ElementId>();

        if (doc == null)
        {
            message = "Revit document is unavailable.";
            return false;
        }

        if (doc.IsReadOnly)
        {
            message = "The current Revit document is read-only.";
            return false;
        }

        // Non-workshared models do not require checkout.
        if (!doc.IsWorkshared) return true;

        if (elementIds == null || elementIds.Count == 0)
        {
            return true;
        }

        try
        {
            var validIds = elementIds
                .Where(id => id != null && id != ElementId.InvalidElementId)
                .Distinct()
                .ToList();

            if (validIds.Count == 0)
            {
                return true;
            }

            // Identify which elements need checkout vs already owned by current user
            var needCheckout = new List<ElementId>();
            var failed = new List<ElementId>();

            foreach (var id in validIds)
            {
                var status = WorksharingUtils.GetCheckoutStatus(doc, id);
                if (status == CheckoutStatus.OwnedByOtherUser)
                {
                    failed.Add(id);
                    uneditableIds.Add(id);
                }
                else if (status != CheckoutStatus.OwnedByCurrentUser)
                {
                    needCheckout.Add(id);
                }
            }

            if (needCheckout.Count > 0)
            {
                // Attempt to obtain ownership in one batch as recommended by Autodesk.
                ICollection<ElementId> checkedOut = WorksharingUtils.CheckoutElements(doc, needCheckout);

                foreach (var id in needCheckout)
                {
                    if (!checkedOut.Contains(id) && WorksharingUtils.GetCheckoutStatus(doc, id) != CheckoutStatus.OwnedByCurrentUser)
                    {
                        failed.Add(id);
                        uneditableIds.Add(id);
                    }
                }
            }

            if (failed.Count == 0) return true;

            var details = new List<string>();
            foreach (var id in failed.Take(10))
            {
                try
                {
                    var status = WorksharingUtils.GetCheckoutStatus(doc, id);
                    string owner = string.Empty;

                    try
                    {
                        var tooltip = WorksharingUtils.GetWorksharingTooltipInfo(doc, id);
                        owner = tooltip?.Owner ?? string.Empty;
                    }
                    catch { }

                    var element = doc.GetElement(id);
                    var name = element?.Name ?? "Unknown element";

                    details.Add(
                        $"{id} ({name}) - {status}" +
                        (string.IsNullOrWhiteSpace(owner) ? string.Empty : $" - Owner: {owner}"));
                }
                catch
                {
                    details.Add(id.ToString());
                }
            }

            message = "SheetExport could not obtain edit permission for " +
                      $"{failed.Count} element(s).\n\n" +
                      string.Join("\n", details) +
                      (failed.Count > 10 ? $"\n...and {failed.Count - 10} more element(s)." : string.Empty);

            // If ALL valid elements are uneditable, return false; otherwise true so remaining elements can be updated
            return uneditableIds.Count < validIds.Count;
        }
        catch (CentralFileCommunicationException ex)
        {
            message = "Unable to update the Revit model.\n\n" +
                      "Reason: The Central Model cannot be reached.\n\n" +
                      "Possible causes:\n" +
                      "• Network or VPN connection is unavailable\n" +
                      "• Central Model server/storage is offline\n" +
                      "• Central file has been moved or deleted\n\n" +
                      $"Details: {ex.Message}";
            return false;
        }
        catch (CentralModelAccessDeniedException ex)
        {
            message = "Unable to update the Revit model.\n\n" +
                      "Reason: Access to the Central Model was denied.\n\n" +
                      "Possible causes:\n" +
                      "• You do not have edit permission for the Central Model\n" +
                      "• File permissions on the central repository are restricted\n\n" +
                      $"Details: {ex.Message}";
            return false;
        }
        catch (CentralModelException ex)
        {
            message = "Unable to update the Revit model.\n\n" +
                      "Reason: Revit could not access the Central Model.\n\n" +
                      $"Details: {ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            message = "Unable to obtain edit permission for the selected elements.\n\n" +
                      $"Details: {ex.Message}";
            return false;
        }
    }
}
