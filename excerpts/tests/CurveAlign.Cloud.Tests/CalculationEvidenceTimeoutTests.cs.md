# `tests/CurveAlign.Cloud.Tests/CalculationEvidenceTimeoutTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static async Task AssertLocalBindingAsync(
        NpgsqlDataSource dataSource,
        Guid sessionId,
        Guid assignmentId,
        string expectedStatus,
        long expectedSequence)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT sessions.compute_assignment_id, sessions.status,
                   sessions.current_sequence, assignments.status,
                   assignments.current_sequence
            FROM calculation_sessions sessions
            INNER JOIN compute_assignments assignments
                ON assignments.id = sessions.compute_assignment_id
            WHERE sessions.id = @session_id
              AND assignments.id = @assignment_id;
            """);
        command.Parameters.AddWithValue("session_id", sessionId);
        command.Parameters.AddWithValue("assignment_id", assignmentId);
        await using var reader = await command.ExecuteReaderAsync(
            TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(
            TestContext.Current.CancellationToken));
        Assert.Equal(assignmentId, reader.GetGuid(0));
        Assert.Equal(expectedStatus, reader.GetString(1));
        Assert.Equal(expectedSequence, reader.GetInt64(2));
        Assert.Equal(expectedStatus, reader.GetString(3));
        Assert.Equal(expectedSequence, reader.GetInt64(4));
    }
```
