namespace Doka.EntityFrameworkCore.SafeMigrations.Tests;

/// <summary>
/// Pins canonical and selected JSON views, exact blocker ordering and rejection before partial output is written.
/// </summary>
public sealed class SafeMigrationReportSelectionTests
{
    /// <summary>
    /// Keeps deferred origin metadata in the nonmatching view while allowing a report with no proven blocker.
    /// </summary>
    [Fact]
    public void DeferredAssessment_RemainsVisibleWithoutBecomingAProvenBlocker()
    {
        // Arrange
        var origin = new SafeMigrationDeferredOrigin(
            "20260925000002_DataPreparation",
            1,
            typeof(SqlOperation).FullName!);

        var assessment = new SafeMigrationAssessment(
            2,
            typeof(SafeMigrationOperation).FullName!,
            isSafeOperation: true,
            SafeMigrationOperationKind.EnsureIndex,
            "ux_records_code",
            observedState: null,
            SafeMigrationAction.ValidateAtRuntime,
            postconditionSatisfied: null,
            "runtime_validation_required",
            "projected_structure_state_unknown",
            "runtime_validation_required",
            SafeMigrationOperationalImpact.Unknown,
            differences: null,
            deferredOrigin: origin);

        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.RuntimeValidationRequired,
            [assessment]);

        // Act
        using var nonMatching = JsonDocument.Parse(
            SafeMigrationReportJson.SerializeToUtf8Bytes(
                report,
                SafeMigrationReportSelection.NonMatching));

        using var blockingOnly = JsonDocument.Parse(
            SafeMigrationReportJson.SerializeToUtf8Bytes(
                report,
                SafeMigrationReportSelection.BlockingOnly));

        var blockedFailure = Record.Exception(report.ThrowIfBlocked);

        // Assert
        var deferred = nonMatching
            .RootElement
            .GetProperty("assessments")[0];

        var deferredOrigin = deferred.GetProperty("deferredOrigin");

        Assert.Equal(
            "20260925000002_DataPreparation",
            deferredOrigin
                .GetProperty("migrationId")
                .GetString());

        Assert.Equal(
            1,
            deferredOrigin
                .GetProperty("operationOrdinal")
                .GetInt32());

        Assert.Equal(
            typeof(SqlOperation).FullName,
            deferredOrigin
                .GetProperty("operationType")
                .GetString());

        Assert.Empty(
            blockingOnly
                .RootElement
                .GetProperty("assessments")
                .EnumerateArray());

        Assert.Null(blockedFailure);
    }

    /// <summary>
    /// Preserves the complete selected order, source metadata and buffer/writer parity without altering canonical
    /// JSON.
    /// </summary>
    [Fact]
    public void CompleteView_IsSelfDescribingAndPreservesTheCompleteSourceOrder()
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Blocked,
            [
                Assessment(9, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true),
                Assessment(3, SafeMigrationObservedState.Different, SafeMigrationAction.RejectDifferent, false),
                ProviderAssessment(14),
            ]);

        using var stream = new MemoryStream();

        // Act
        var bytes = SafeMigrationReportJson.SerializeToUtf8Bytes(
            report,
            SafeMigrationReportSelection.Complete);

        using (var writer = new Utf8JsonWriter(stream))
        {
            SafeMigrationReportJson.Write(writer, report, SafeMigrationReportSelection.Complete);
        }

        using var canonicalDocument = JsonDocument.Parse(SafeMigrationReportJson.SerializeToUtf8Bytes(report));
        using var document = JsonDocument.Parse(bytes);

        // Assert
        var root = document.RootElement;
        var sourceReport = root.GetProperty("sourceReport");

        Assert.Equal(
            3,
            root
                .GetProperty("schemaVersion")
                .GetInt32());

        Assert.Equal(
            "safe_migration_report_view",
            root
                .GetProperty("documentKind")
                .GetString());

        Assert.Equal(
            "complete",
            root
                .GetProperty("selection")
                .GetString());

        Assert.Equal(
            report.SchemaVersion,
            sourceReport
                .GetProperty("schemaVersion")
                .GetInt32());

        Assert.Equal(
            report.InstanceId,
            sourceReport
                .GetProperty("instanceId")
                .GetString());

        Assert.Equal(
            report.TargetMigrationId,
            sourceReport
                .GetProperty("targetMigrationId")
                .GetString());

        Assert.Equal(
            report.ModelFingerprint,
            sourceReport
                .GetProperty("modelFingerprint")
                .GetString());

        Assert.Equal(
            report.ContractFingerprint,
            sourceReport
                .GetProperty("contractFingerprint")
                .GetString());

        Assert.Equal(
            report.Environment.ServerVersion,
            sourceReport
                .GetProperty("environment")
                .GetProperty("serverVersion")
                .GetString());

        Assert.Equal(
            report.Assessments.Count,
            sourceReport
                .GetProperty("totalAssessmentCount")
                .GetInt32());

        Assert.Equal(
            report.UnexpectedObjects.Count,
            sourceReport
                .GetProperty("totalUnexpectedObjectCount")
                .GetInt32());

        Assert.Equal(
            3,
            root
                .GetProperty("includedAssessmentCount")
                .GetInt32());

        Assert.Equal(
            2,
            root
                .GetProperty("includedUnexpectedObjectCount")
                .GetInt32());

        Assert.Equal(
            [9, 3, 14],
            root
                .GetProperty("assessments")
                .EnumerateArray()
                .Select(static assessment => assessment
                    .GetProperty("ordinal")
                    .GetInt32()));

        Assert.Equal(
            2,
            root
                .GetProperty("unexpectedObjects")
                .GetArrayLength());

        Assert.Equal(bytes, stream.ToArray());

        Assert.False(canonicalDocument.RootElement.TryGetProperty("documentKind", out _));
        Assert.Equal(
            report.SchemaVersion,
            canonicalDocument
                .RootElement
                .GetProperty("schemaVersion")
                .GetInt32());
    }

    /// <summary>
    /// Retains unresolved safe and provider-owned assessments in original order while excluding only converged safe
    /// entries.
    /// </summary>
    [Fact]
    public void NonMatchingView_ExcludesOnlyFullyConvergedSafeAssessments()
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.ReadyWithProviderOperations,
            [
                Assessment(0, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true),
                Assessment(1, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, false),
                Assessment(2, SafeMigrationObservedState.Missing, SafeMigrationAction.Apply, false),
                Assessment(3, SafeMigrationObservedState.TransitionReady, SafeMigrationAction.Repair, false),
                ProviderAssessment(4),
            ]);

        // Act
        using var document = JsonDocument.Parse(
            SafeMigrationReportJson.SerializeToUtf8Bytes(
                report,
                SafeMigrationReportSelection.NonMatching));

        // Assert
        var root = document.RootElement;

        Assert.Equal(
            "non_matching",
            root
                .GetProperty("selection")
                .GetString());

        Assert.Equal(
            4,
            root
                .GetProperty("includedAssessmentCount")
                .GetInt32());

        Assert.Equal(
            2,
            root
                .GetProperty("includedUnexpectedObjectCount")
                .GetInt32());

        Assert.Equal(
            [1, 2, 3, 4],
            root
                .GetProperty("assessments")
                .EnumerateArray()
                .Select(static assessment => assessment
                    .GetProperty("ordinal")
                    .GetInt32()));
    }

    /// <summary>
    /// Selects exactly the four rejecting safe actions and excludes provider entries and unexpected-object detail.
    /// </summary>
    [Fact]
    public void BlockingOnlyPreflightView_IncludesExactlyTheRejectActions()
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Blocked,
            [
                Assessment(0, SafeMigrationObservedState.Missing, SafeMigrationAction.Apply, false),
                Assessment(1, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true),
                Assessment(2, SafeMigrationObservedState.TransitionReady, SafeMigrationAction.Repair, false),
                Assessment(3, SafeMigrationObservedState.Different, SafeMigrationAction.RejectDifferent, false),
                Assessment(4, SafeMigrationObservedState.Unsupported, SafeMigrationAction.RejectUnsupported, false),
                Assessment(5, SafeMigrationObservedState.DataBlocked, SafeMigrationAction.RejectDataBlocked, false),
                Assessment(
                    6,
                    SafeMigrationObservedState.PrerequisiteMissing,
                    SafeMigrationAction.RejectPrerequisiteMissing,
                    false),
                ProviderAssessment(7),
            ]);

        // Act
        using var document = JsonDocument.Parse(
            SafeMigrationReportJson.SerializeToUtf8Bytes(
                report,
                SafeMigrationReportSelection.BlockingOnly));

        // Assert
        var root = document.RootElement;

        Assert.Equal(
            "blocking_only",
            root
                .GetProperty("selection")
                .GetString());

        Assert.Equal(
            4,
            root
                .GetProperty("includedAssessmentCount")
                .GetInt32());

        Assert.Equal(
            0,
            root
                .GetProperty("includedUnexpectedObjectCount")
                .GetInt32());

        Assert.Equal(
            [3, 4, 5, 6],
            root
                .GetProperty("assessments")
                .EnumerateArray()
                .Select(static assessment => assessment
                    .GetProperty("ordinal")
                    .GetInt32()));

        Assert.Empty(
            root
                .GetProperty("unexpectedObjects")
                .EnumerateArray());
    }

    /// <summary>
    /// Selects only safe postconditions explicitly known to fail, not unknown or provider-owned results.
    /// </summary>
    [Fact]
    public void BlockingOnlyPostflightView_IncludesOnlyFailedSafePostconditions()
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Postflight,
            SafeMigrationReportStatus.Blocked,
            [
                Assessment(0, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true),
                Assessment(1, SafeMigrationObservedState.Different, SafeMigrationAction.RejectDifferent, false),
                Assessment(2, SafeMigrationObservedState.Missing, SafeMigrationAction.Apply, false),
                Assessment(3, SafeMigrationObservedState.Different, SafeMigrationAction.RejectDifferent, null),
                ProviderAssessment(4, postconditionSatisfied: false),
            ]);

        // Act
        using var document = JsonDocument.Parse(
            SafeMigrationReportJson.SerializeToUtf8Bytes(
                report,
                SafeMigrationReportSelection.BlockingOnly));

        // Assert
        var root = document.RootElement;

        Assert.Equal(
            [1, 2],
            root
                .GetProperty("assessments")
                .EnumerateArray()
                .Select(static assessment => assessment
                    .GetProperty("ordinal")
                    .GetInt32()));
    }

    /// <summary>
    /// Writes an explicitly empty blocking selection for a ready report while respecting caller indentation
    /// options.
    /// </summary>
    [Fact]
    public void BlockingOnlyView_RepresentsANonBlockedReportAsAnEmptyView()
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Ready,
            [Assessment(0, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true)]);

        using var stream = new MemoryStream();

        // Act
        using (var writer = new Utf8JsonWriter(
            stream,
            new JsonWriterOptions
            {
                Indented = true,
            }))
        {
            SafeMigrationReportJson.Write(writer, report, SafeMigrationReportSelection.BlockingOnly);
        }

        using var document = JsonDocument.Parse(stream.ToArray());

        // Assert
        var root = document.RootElement;

        Assert.Equal(
            0,
            root
                .GetProperty("includedAssessmentCount")
                .GetInt32());

        Assert.Empty(
            root
                .GetProperty("assessments")
                .EnumerateArray());

        Assert.Contains((byte)'\n', stream.ToArray());
    }

    /// <summary>
    /// Retains exact late-blocker ordinals from a large report without imposing a machine-dependent performance
    /// limit.
    /// </summary>
    [Fact]
    public void BlockingOnlyView_SelectsTailBlockersFromFiftyThousandOrderedAssessments()
    {
        // Arrange
        const int assessmentCount = 50_000;
        var assessments = new SafeMigrationAssessment[assessmentCount];
        for (var index = 0; index < assessmentCount; index++)
        {
            assessments[index] = Assessment(
                index,
                SafeMigrationObservedState.Matching,
                SafeMigrationAction.NoOp,
                postconditionSatisfied: true);
        }

        assessments[^4] = Assessment(
            assessmentCount - 4,
            SafeMigrationObservedState.Different,
            SafeMigrationAction.RejectDifferent,
            postconditionSatisfied: false);

        assessments[^3] = Assessment(
            assessmentCount - 3,
            SafeMigrationObservedState.Unsupported,
            SafeMigrationAction.RejectUnsupported,
            postconditionSatisfied: false);

        assessments[^2] = Assessment(
            assessmentCount - 2,
            SafeMigrationObservedState.DataBlocked,
            SafeMigrationAction.RejectDataBlocked,
            postconditionSatisfied: false);

        assessments[^1] = Assessment(
            assessmentCount - 1,
            SafeMigrationObservedState.PrerequisiteMissing,
            SafeMigrationAction.RejectPrerequisiteMissing,
            postconditionSatisfied: false);

        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Blocked,
            assessments);

        // Act
        using var document = JsonDocument.Parse(
            SafeMigrationReportJson.SerializeToUtf8Bytes(
                report,
                SafeMigrationReportSelection.BlockingOnly));

        // Assert
        var root = document.RootElement;

        Assert.Equal(
            assessmentCount,
            root
                .GetProperty("sourceReport")
                .GetProperty("totalAssessmentCount")
                .GetInt32());

        Assert.Equal(
            4,
            root
                .GetProperty("includedAssessmentCount")
                .GetInt32());

        Assert.Equal(
            [assessmentCount - 4, assessmentCount - 3, assessmentCount - 2, assessmentCount - 1],
            root
                .GetProperty("assessments")
                .EnumerateArray()
                .Select(static assessment => assessment
                    .GetProperty("ordinal")
                    .GetInt32()));
    }

    /// <summary>
    /// Rejects a contradictory blocked report identically through both render APIs before any bytes are buffered.
    /// </summary>
    [Fact]
    public void BlockingOnlyView_RejectsABlockedReportWithoutSelectedEvidenceBeforeWriting()
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Blocked,
            [Assessment(0, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true)]);

        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);

        // Act
        var serializeFailure = Record.Exception(() =>
            SafeMigrationReportJson.SerializeToUtf8Bytes(report, SafeMigrationReportSelection.BlockingOnly));

        var writeFailure = Record.Exception(() =>

            // WHY: Record.Exception completes this callback before the using scope of writer ends.
            // ReSharper disable once AccessToDisposedClosure
            SafeMigrationReportJson.Write(writer, report, SafeMigrationReportSelection.BlockingOnly));

        // Assert
        var serializeException = Assert.IsType<InvalidOperationException>(serializeFailure);
        var writeException = Assert.IsType<InvalidOperationException>(writeFailure);

        Assert.Contains("no assessment selected as blocking", serializeException.Message, StringComparison.Ordinal);
        Assert.Equal(serializeException.Message, writeException.Message);
        Assert.Equal(0, stream.Length);
        Assert.Equal(0, writer.BytesPending);
    }

    /// <summary>
    /// Rejects unknown selection values through both render APIs without emitting a partial JSON document.
    /// </summary>
    /// <param name="value">
    /// The invalid numeric selection value supplied to both report renderers.
    /// </param>
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(int.MaxValue)]
    public void ReportView_RejectsUndefinedSelectionsBeforeWriting(
        int value
    )
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Ready,
            [Assessment(0, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true)]);

        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        var selection = (SafeMigrationReportSelection)value;

        // Act
        var serializeFailure = Record.Exception(() =>
            SafeMigrationReportJson.SerializeToUtf8Bytes(report, selection));

        var writeFailure = Record.Exception(() =>

            // WHY: Record.Exception completes this callback before the using scope of writer ends.
            // ReSharper disable once AccessToDisposedClosure
            SafeMigrationReportJson.Write(writer, report, selection));

        // Assert
        var serializeException = Assert.IsType<ArgumentOutOfRangeException>(serializeFailure);
        var writeException = Assert.IsType<ArgumentOutOfRangeException>(writeFailure);

        Assert.Equal("selection", serializeException.ParamName);
        Assert.Equal("selection", writeException.ParamName);
        Assert.Equal(0, stream.Length);
        Assert.Equal(0, writer.BytesPending);
    }

    /// <summary>Rejects each missing input before writing any partial report bytes.</summary>
    /// <param name="input">The missing serializer report, writer or writer report input.</param>
    /// <param name="expectedParameter">The exact rejected argument name.</param>
    [Theory]
    [InlineData(0, "report")]
    [InlineData(1, "writer")]
    [InlineData(2, "report")]
    public void ReportView_RejectsNullInputsBeforeWriting(
        int input,
        string expectedParameter
    )
    {
        // Arrange
        var report = CreateReport(
            SafeMigrationReportMode.Preflight,
            SafeMigrationReportStatus.Ready,
            [Assessment(0, SafeMigrationObservedState.Matching, SafeMigrationAction.NoOp, true)]);

        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);

        Action render = input switch
        {
            0 => () => SafeMigrationReportJson.SerializeToUtf8Bytes(null!, SafeMigrationReportSelection.Complete),
            1 => () => SafeMigrationReportJson.Write(null!, report, SafeMigrationReportSelection.Complete),

            // WHY: Record.Exception below runs the selected delegate before the using scope of writer ends.
            // ReSharper disable once AccessToDisposedClosure
            2 => () => SafeMigrationReportJson.Write(writer, null!, SafeMigrationReportSelection.Complete),
            _ => throw new ArgumentOutOfRangeException(nameof(input)),
        };

        // Act
        var failure = Record.Exception(render);

        // Assert
        Assert.Equal(
            expectedParameter,
            Assert.IsType<ArgumentNullException>(failure)
                .ParamName);

        Assert.Equal(0, stream.Length);
        Assert.Equal(0, writer.BytesPending);
    }

    private static SafeMigrationRunReport CreateReport(
        SafeMigrationReportMode mode,
        SafeMigrationReportStatus status,
        IReadOnlyList<SafeMigrationAssessment> assessments
    ) => new(
        mode,
        status,
        new DateTimeOffset(
            2026,
            9,
            10,
            8,
            30,
            0,
            TimeSpan.Zero),
        "instance-7f3a",
        new SafeMigrationProviderEnvironment("mysql_mariadb", "mariadb", "11.8.8"),
        "202609100830_Application",
        $"safe-relational-model:v1:mysql_mariadb:sha256:{new string('a', 64)}",
        new string('b', 64),
        assessments,
        [
            new SafeMigrationUnexpectedObject(
                SafeMigrationDatabaseObjectKind.Table,
                schema: null,
                table: null,
                "legacy_table",
                "unexpected_table"),
            new SafeMigrationUnexpectedObject(
                SafeMigrationDatabaseObjectKind.Index,
                schema: null,
                "items",
                "ix_items_legacy",
                "unexpected_index"),
        ]);

    private static SafeMigrationAssessment Assessment(
        int ordinal,
        SafeMigrationObservedState observedState,
        SafeMigrationAction action,
        bool? postconditionSatisfied
    ) => new(
        ordinal,
        typeof(SafeMigrationOperation).FullName!,
        isSafeOperation: true,
        SafeMigrationOperationKind.EnsureColumn,
        $"column_{ordinal.ToString(CultureInfo.InvariantCulture)}",
        observedState,
        action,
        postconditionSatisfied,
        "assessment");

    private static SafeMigrationAssessment ProviderAssessment(
        int ordinal,
        bool? postconditionSatisfied = null
    ) => new(
        ordinal,
        typeof(MigrationOperation).FullName!,
        isSafeOperation: false,
        operationKind: null,
        objectName: null,
        observedState: null,
        action: null,
        postconditionSatisfied,
        "provider_owned_not_analyzed");
}
