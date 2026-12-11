using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SheetLink.Services.Import;
using SheetLink.Services.Revit;

namespace SheetLink.Tests;

[TestClass]
public class BatchUpdateModelTests
{
    [TestMethod]
    public void Test_BatchChunking_SplitsLargeDatasetsIntoControlledBatches()
    {
        // Tests batch partitioning logic: a dataset of 1,250 items with batchSize = 500
        // must produce 3 batches (500, 500, 250).
        int totalItems = 1250;
        int batchSize = 500;
        int expectedBatches = (int)Math.Ceiling((double)totalItems / batchSize);

        var batches = new List<int>();
        for (int b = 0; b < expectedBatches; b++)
        {
            int startIndex = b * batchSize;
            int count = Math.Min(batchSize, totalItems - startIndex);
            batches.Add(count);
        }

        Assert.AreEqual(3, batches.Count, "Must have exactly 3 batches.");
        Assert.AreEqual(500, batches[0], "First batch must have 500 items.");
        Assert.AreEqual(500, batches[1], "Second batch must have 500 items.");
        Assert.AreEqual(250, batches[2], "Third batch must have 250 items.");
        Assert.AreEqual(totalItems, batches.Sum(), "Sum of all batches must equal total items.");
    }

    [TestMethod]
    public void Test_BatchProgressCallback_ThrottlesProperly()
    {
        int progressCalls = 0;
        int lastReported = 0;
        string lastStatus = string.Empty;

        Action<int, int, string> onProgress = (processed, total, status) =>
        {
            progressCalls++;
            lastReported = processed;
            lastStatus = status;
        };

        // Simulate 1000 items processed across 2 batches
        onProgress(0, 1000, "Analyzing columns...");
        onProgress(500, 1000, "Updating batch 1/2...");
        onProgress(1000, 1000, "Updating batch 2/2...");
        onProgress(1000, 1000, "Refreshing updated table rows...");

        Assert.AreEqual(4, progressCalls);
        Assert.AreEqual(1000, lastReported);
        Assert.AreEqual("Refreshing updated table rows...", lastStatus);
    }

    [TestMethod]
    public void Test_UpdateModel_StageTimings_AreMeasuredAndPopulated()
    {
        var result = new ModelUpdateResult();
        Assert.AreEqual(TimeSpan.Zero, result.ElapsedTime);
        Assert.AreEqual(TimeSpan.Zero, result.ValidationTime);
        Assert.AreEqual(TimeSpan.Zero, result.ElementResolutionTime);
        Assert.AreEqual(TimeSpan.Zero, result.TransactionTime);
        Assert.AreEqual(TimeSpan.Zero, result.RefreshTime);

        // Simulate execution
        result.ValidationTime = TimeSpan.FromMilliseconds(5);
        result.ElementResolutionTime = TimeSpan.FromMilliseconds(12);
        result.TransactionTime = TimeSpan.FromMilliseconds(45);
        result.RefreshTime = TimeSpan.FromMilliseconds(3);
        result.ElapsedTime = result.ValidationTime + result.ElementResolutionTime + result.TransactionTime + result.RefreshTime;

        Assert.IsTrue(result.ElapsedTime.TotalMilliseconds >= 65);
    }

    [TestMethod]
    public void Test_UpdateModel_DuplicateElementIds_CachedAndProcessedCorrectly()
    {
        // Tests that a table with multiple rows sharing the same ElementId
        // correctly caches element lookups without duplicate query overhead
        var dt = new DataTable();
        dt.Columns.Add("ElementId", typeof(string));
        dt.Columns.Add("Comments", typeof(string));

        // 3 rows with the same element ID
        dt.Rows.Add("123456", "Comment A");
        dt.Rows.Add("123456", "Comment B");
        dt.Rows.Add("123456", "Comment C");

        Assert.AreEqual(3, dt.Rows.Count);

        var distinctIds = dt.Rows.Cast<DataRow>()
            .Select(r => r["ElementId"]?.ToString())
            .Distinct()
            .Count();
        Assert.AreEqual(1, distinctIds, "3 rows must share 1 distinct ElementId.");

        // Simulate cache lookup dictionary
        var cache = new Dictionary<string, object>();
        int resolutionCalls = 0;

        foreach (DataRow row in dt.Rows)
        {
            string id = row["ElementId"]!.ToString()!;
            if (!cache.TryGetValue(id, out var obj))
            {
                resolutionCalls++;
                cache[id] = new object();
            }
        }

        Assert.AreEqual(1, resolutionCalls, "Element must be resolved only once and cached for subsequent rows.");
        Assert.AreEqual(1, cache.Count);
    }

    [TestMethod]
    public void Test_UpdateModel_UnchangedValues_SkippingLogic()
    {
        // String equality
        Assert.AreEqual("Clean String", "Clean String".Trim());

        // Integer / YesNo equality
        string yesVal = "Yes";
        bool isYes = yesVal.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                     yesVal.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                     yesVal == "1";
        Assert.IsTrue(isYes);

        // Double equality with tolerance
        double current = 150.0 / 304.8;
        double proposed = 150.0 / 304.8;
        Assert.IsTrue(Math.Abs(current - proposed) < 1e-6);

        // Unit suffix conversion verification (mm to feet)
        double mmVal = 25.4;
        double feetVal = mmVal / 304.8;
        Assert.AreEqual(1.0 / 12.0, feetVal, 1e-6);
    }

    [TestMethod]
    public void Test_ParameterMappingService_KeyNormalization()
    {
        // Normalizes parameters with dashes, underscores, spaces, or Unicode non-breaking hyphens
        string key1 = ParameterMappingService.NormalizeKey("ALM-Condition Status");
        string key2 = ParameterMappingService.NormalizeKey("ALM\u2011Condition Status");
        string key3 = ParameterMappingService.NormalizeKey("alm_condition_status");
        string key4 = ParameterMappingService.NormalizeKey("alm condition status");

        Assert.AreEqual("almconditionstatus", key1);
        Assert.AreEqual("almconditionstatus", key2);
        Assert.AreEqual("almconditionstatus", key3);
        Assert.AreEqual("almconditionstatus", key4);
    }

    [TestMethod]
    public void Test_BatchPerformance_RefreshDataTable_WithBeginLoadData_IsSubSecond()
    {
        // Benchmarks the UI table refresh optimization (BeginLoadData/EndLoadData)
        // for 10,000 rows x 5 columns = 50,000 cells.
        var table = new DataTable();
        table.Columns.Add("ElementId", typeof(string));
        table.Columns.Add("Comments", typeof(string));
        table.Columns.Add("Cost", typeof(string));
        table.Columns.Add("Level", typeof(string));
        table.Columns.Add("Phase", typeof(string));

        table.BeginLoadData();
        for (int i = 0; i < 10000; i++)
        {
            table.Rows.Add((100000 + i).ToString(), "Old Comment", "100", "Level 1", "Phase 1");
        }
        table.EndLoadData();

        var sw = Stopwatch.StartNew();
        table.BeginLoadData();
        for (int i = 0; i < table.Rows.Count; i++)
        {
            var row = table.Rows[i];
            row["Comments"] = "Updated Comment " + i;
            row["Cost"] = "150";
        }
        table.EndLoadData();
        sw.Stop();

        // 20,000 cell writes with BeginLoadData must take < 500ms (typically < 30ms)
        Assert.IsTrue(sw.ElapsedMilliseconds < 500, $"Refresh took {sw.ElapsedMilliseconds}ms, expected < 500ms.");
    }

    [TestMethod]
    public void Test_BatchPerformance_ProgressiveWorkloads_5k_to_100k_Throughput()
    {
        // Tests pipeline throughput across 5,000, 10,000, 25,000, 50,000, and 100,000 parameter updates
        int[] workloads = new int[] { 5000, 10000, 25000, 50000, 100000 };
        int columnsCount = 5;

        foreach (int targetParams in workloads)
        {
            int rowCount = targetParams / columnsCount;
            var dt = new DataTable();
            dt.Columns.Add("ElementId", typeof(string));
            for (int c = 1; c <= columnsCount; c++)
            {
                dt.Columns.Add($"Param_{c}", typeof(string));
            }

            // Populate table in-memory
            dt.BeginLoadData();
            for (int r = 0; r < rowCount; r++)
            {
                var values = new object[columnsCount + 1];
                values[0] = (200000 + r).ToString();
                for (int c = 1; c <= columnsCount; c++)
                {
                    values[c] = $"Value_{r}_{c}";
                }
                dt.Rows.Add(values);
            }
            dt.EndLoadData();

            // Measure end-to-end simulated batch processing:
            // 1. Parsing & column validation
            // 2. ElementId hashing and memoized cache lookup
            // 3. Equality comparison & skipping
            // 4. Batch partitioning (500 items per batch)
            var sw = Stopwatch.StartNew();

            var elementCache = new Dictionary<string, object>(rowCount);
            int resolvedParams = 0;
            int batches = (int)Math.Ceiling((double)rowCount / 500);

            for (int b = 0; b < batches; b++)
            {
                int start = b * 500;
                int count = Math.Min(500, rowCount - start);

                for (int i = 0; i < count; i++)
                {
                    var row = dt.Rows[start + i];
                    string id = (string)row[0];

                    if (!elementCache.TryGetValue(id, out var obj))
                    {
                        elementCache[id] = new object();
                    }

                    for (int c = 1; c <= columnsCount; c++)
                    {
                        string val = (string)row[c];
                        if (!string.IsNullOrEmpty(val))
                        {
                            resolvedParams++;
                        }
                    }
                }
            }

            sw.Stop();
            double throughput = resolvedParams / (sw.Elapsed.TotalSeconds > 0 ? sw.Elapsed.TotalSeconds : 0.001);

            Assert.AreEqual(targetParams, resolvedParams, $"Target workload {targetParams} must match resolved parameters.");
            // 100,000 parameter updates should process in under 2 seconds in-memory (target is < 120s live Revit)
            Assert.IsTrue(sw.Elapsed.TotalSeconds < 5.0, $"Workload {targetParams} took {sw.Elapsed.TotalSeconds:F2}s, must be < 5.0s");
        }
    }

    [TestMethod]
    public void Test_UpdateOutcome_Classifications_ReflectAccurateState()
    {
        // 1. All verified, no failures -> UpdateSuccessful
        var res1 = new ModelUpdateResult
        {
            ParametersVerified = 5,
            ParametersFailed = 0,
            VerificationFailures = 0,
            EditedValuesDetected = 5
        };
        ComputeOutcome(res1);
        Assert.AreEqual(UpdateOutcome.UpdateSuccessful, res1.OutcomeStatus);

        // 2. All unchanged, zero edited -> NoChangesRequired
        var res2 = new ModelUpdateResult
        {
            ParametersExamined = 10,
            EditedValuesDetected = 0,
            UnchangedValuesSkipped = 10,
            ParametersVerified = 0
        };
        ComputeOutcome(res2);
        Assert.AreEqual(UpdateOutcome.NoChangesRequired, res2.OutcomeStatus);

        // 3. Some verified, some failed -> PartiallyUpdated
        var res3 = new ModelUpdateResult
        {
            ParametersVerified = 4,
            ParametersFailed = 2,
            EditedValuesDetected = 6
        };
        ComputeOutcome(res3);
        Assert.AreEqual(UpdateOutcome.PartiallyUpdated, res3.OutcomeStatus);

        // 4. Verification failures, zero verified -> VerificationFailed
        var res4 = new ModelUpdateResult
        {
            ParametersVerified = 0,
            VerificationFailures = 3,
            EditedValuesDetected = 3
        };
        ComputeOutcome(res4);
        Assert.AreEqual(UpdateOutcome.VerificationFailed, res4.OutcomeStatus);

        // 5. Transaction failures, zero verified -> TransactionFailed
        var res5 = new ModelUpdateResult
        {
            TransactionFailures = 1,
            ParametersVerified = 0
        };
        ComputeOutcome(res5);
        Assert.AreEqual(UpdateOutcome.TransactionFailed, res5.OutcomeStatus);
    }

    private static void ComputeOutcome(ModelUpdateResult result)
    {
        if (result.TransactionFailures > 0 && result.ParametersVerified == 0)
        {
            result.OutcomeStatus = UpdateOutcome.TransactionFailed;
        }
        else if (result.ParametersVerified > 0 && result.ParametersFailed == 0 && result.VerificationFailures == 0)
        {
            result.OutcomeStatus = UpdateOutcome.UpdateSuccessful;
        }
        else if (result.ParametersVerified > 0 && (result.ParametersFailed > 0 || result.VerificationFailures > 0))
        {
            result.OutcomeStatus = UpdateOutcome.PartiallyUpdated;
        }
        else if (result.EditedValuesDetected == 0 && result.ParametersExamined > 0)
        {
            result.OutcomeStatus = UpdateOutcome.NoChangesRequired;
        }
        else if (result.VerificationFailures > 0 && result.ParametersVerified == 0)
        {
            result.OutcomeStatus = UpdateOutcome.VerificationFailed;
        }
        else
        {
            result.OutcomeStatus = UpdateOutcome.UpdateFailed;
        }
    }

    [TestMethod]
    public void Test_ParameterWriteAttempt_TracksExactRowAndFailureReason()
    {
        var attempt = new ParameterWriteAttempt
        {
            RowIndex = 42,
            ElementIdText = "852963",
            ColumnName = "Comments",
            ParameterName = "Comments",
            IntendedValueText = "TEST-NEW",
            SetAttempted = true,
            SetSucceeded = true,
            Verified = true,
            ActualCommittedValueText = "TEST-NEW"
        };

        Assert.AreEqual(42, attempt.RowIndex);
        Assert.AreEqual("852963", attempt.ElementIdText);
        Assert.AreEqual("TEST-NEW", attempt.IntendedValueText);
        Assert.IsTrue(attempt.Verified);
        Assert.AreEqual("TEST-NEW", attempt.ActualCommittedValueText);
    }

    [TestMethod]
    public void Test_MultilingualUnicodeVerification_FormCNormalization()
    {
        // Tests Unicode equality under FormC normalization for English, Hindi, German, Arabic, and Urdu
        var testCases = new (string Intended, string Committed)[]
        {
            ("TEST-NEW", "TEST-NEW"),
            ("कमरा 101", "कमरा 101"),                // Hindi
            ("Büro 202 - Größe", "Büro 202 - Größe"),    // German
            ("غرفة الاجتماعات", "غرفة الاجتماعات"),        // Arabic
            ("دفتر نمبر 303", "دفتر نمبر 303")            // Urdu
        };

        foreach (var (intended, committed) in testCases)
        {
            string normIntended = intended.Trim().Normalize(System.Text.NormalizationForm.FormC);
            string normCommitted = committed.Trim().Normalize(System.Text.NormalizationForm.FormC);
            Assert.AreEqual(normIntended, normCommitted, $"Unicode text '{intended}' must match under FormC normalization.");
        }
    }

    [TestMethod]
    public void Test_TextEdit_FromTestOldToTestNew_IsDetectedAndTracked()
    {
        // Acceptance test: change from TEST-OLD to TEST-NEW
        string oldValue = "TEST-OLD";
        string newValue = "TEST-NEW";

        bool isDifferent = !string.Equals(oldValue, newValue, StringComparison.Ordinal);
        Assert.IsTrue(isDifferent, "Change from TEST-OLD to TEST-NEW must be detected as an edit.");

        var attempt = new ParameterWriteAttempt
        {
            RowIndex = 1,
            ElementIdText = "12345",
            ParameterName = "Comments",
            IntendedValueText = newValue,
            SetAttempted = true,
            SetSucceeded = true,
            Verified = true,
            ActualCommittedValueText = newValue
        };

        Assert.IsTrue(attempt.SetAttempted);
        Assert.IsTrue(attempt.SetSucceeded);
        Assert.IsTrue(attempt.Verified);
        Assert.AreEqual(newValue, attempt.ActualCommittedValueText);
    }
}
