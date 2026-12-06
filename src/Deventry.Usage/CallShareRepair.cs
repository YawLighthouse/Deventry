using Deventry.Core.Sessions;
using Microsoft.Data.Sqlite;

namespace Deventry.Usage;

/// <summary>
/// Shares a turn's cost between its calls again where it was shared before a call was matched to its model however the
/// result named it (DESIGN.md §18, "What's recorded"). On the 1M-context model a result's <c>modelUsage</c> names the
/// model <c>claude-opus-5-5[1m]</c> and its calls <c>claude-opus-5-5</c>, so each call was given nothing, and one more call,
/// named as the result names the model, was given all of the turn: its tokens again, and its cost. Such a turn's calls
/// are shared again from its records, as <see cref="TurnCalls.Share"/> shares a turn's now. The usage history does it once
/// for every turn (version 11), and for a turn another machine's Deventry shared before it did the same.
/// </summary>
internal static class CallShareRepair
{
    /// <summary>
    /// Every turn in the history that needs it. A turn the transcript check corrected then had a record of each name, the
    /// check having taken the calls for a model of their own: the record it added goes, and so does the check, so the turn
    /// is checked again. Returns how many turns were shared again.
    /// </summary>
    public static int RepairHistory(SqliteConnection connection, SqliteTransaction transaction)
    {
        var turns = RemoveCheckedDuplicates(connection, transaction);
        using var find = Command(connection, transaction, $"""
            SELECT DISTINCT rest.turn FROM calls rest JOIN calls shown ON shown.turn = rest.turn
            WHERE rest.kind IN ({(int)CallKind.Compaction}, {(int)CallKind.ClaudeCode}) AND instr(rest.model, '[') > 1 AND rest.model LIKE '%]'
              AND shown.model = substr(rest.model, 1, instr(rest.model, '[') - 1)
            """);
        using (var reader = find.ExecuteReader())
        {
            while (reader.Read())
            {
                turns.Add(reader.GetString(0));
            }
        }
        return turns.Count(turn => Share(connection, transaction, turn, always: true));
    }

    /// <summary>The turns just imported whose calls need it; returns how many were shared again.</summary>
    public static int RepairCalls(SqliteConnection connection, SqliteTransaction transaction, IEnumerable<string> turns) =>
        turns.Distinct(StringComparer.Ordinal).Count(turn => Share(connection, transaction, turn, always: false));

    /// <summary>The records the transcript check added beside one of the same model named with its context window, by turn.</summary>
    private static HashSet<string> RemoveCheckedDuplicates(SqliteConnection connection, SqliteTransaction transaction)
    {
        var records = new List<(long Id, string Turn, string Model)>();
        using (var read = Command(connection, transaction, $"""
            SELECT id, turn, model FROM turns
            WHERE turn IN (SELECT turn FROM events WHERE kind = {(int)UsageEventKind.Checked} AND value = {(int)TurnCheckOutcome.Corrected})
            """))
        using (var reader = read.ExecuteReader())
        {
            while (reader.Read())
            {
                records.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            }
        }
        var turns = new HashSet<string>(StringComparer.Ordinal);
        using var delete = Command(connection, transaction, "DELETE FROM turns WHERE id = $id");
        foreach (var record in records.Where(r => ModelUsageTotals.ModelOf(r.Model) == r.Model
            && records.Any(o => o.Turn == r.Turn && o.Model != r.Model && ModelUsageTotals.ModelOf(o.Model) == r.Model)))
        {
            delete.Parameters.Clear();
            delete.Parameters.AddWithValue("$id", record.Id);
            delete.ExecuteNonQuery();
            turns.Add(record.Turn);
        }
        using var uncheck = Command(connection, transaction, $"DELETE FROM events WHERE turn = $turn AND kind = {(int)UsageEventKind.Checked}");
        foreach (var turn in turns)
        {
            uncheck.Parameters.Clear();
            uncheck.Parameters.AddWithValue("$turn", turn);
            uncheck.ExecuteNonQuery();
        }
        return turns;
    }

    /// <summary>
    /// Shares <paramref name="turn"/>'s cost between its calls again from its records, <paramref name="always"/> or only
    /// when a call for what the stream didn't show is named with a context window beside calls that name the model without
    /// it. Its calls for what the stream didn't show are worked out again; the others keep everything but their cost.
    /// </summary>
    private static bool Share(SqliteConnection connection, SqliteTransaction transaction, string turn, bool always)
    {
        var calls = ReadCalls(connection, transaction, turn);
        var shown = calls.Where(c => c.Call.Kind is CallKind.Call or CallKind.CacheExpired).ToList();
        var rest = calls.Where(c => c.Call.Kind is CallKind.Compaction or CallKind.ClaudeCode).ToList();
        var named = rest.Any(r => ModelUsageTotals.ModelOf(r.Call.Model) is var model && model != r.Call.Model && shown.Any(c => c.Call.Model == model));
        var (usage, end) = ReadRecords(connection, transaction, turn);
        // Calls for what the stream didn't show come after those it did, as the turn's end added them.
        if (!(always || named) || calls.Count == 0 || usage.IsEmpty || shown.Where((c, i) => c.Call.Seq != i + 1).Any())
        {
            return false;
        }
        bool compacted;
        using (var compaction = Command(connection, transaction, $"SELECT 1 FROM events WHERE turn = $turn AND kind = {(int)UsageEventKind.Compacted}"))
        {
            compaction.Parameters.AddWithValue("$turn", turn);
            compacted = rest.Any(r => r.Call.Kind == CallKind.Compaction) || compaction.ExecuteScalar() is not null;
        }
        var shared = TurnCalls.Share([.. shown.Select(c => ModelCallOf(c.Call))], usage, compacted, rest.Count > 0 ? rest[0].Call.Timestamp : end);

        using var remove = Command(connection, transaction, $"DELETE FROM calls WHERE turn = $turn AND kind IN ({(int)CallKind.Compaction}, {(int)CallKind.ClaudeCode})");
        remove.Parameters.AddWithValue("$turn", turn);
        remove.ExecuteNonQuery();
        using var price = Command(connection, transaction, "UPDATE calls SET cost_usd = $cost WHERE id = $id");
        for (var i = 0; i < shown.Count; i++)
        {
            price.Parameters.Clear();
            price.Parameters.AddWithValue("$cost", shared[i].CostUsd);
            price.Parameters.AddWithValue("$id", shown[i].Id);
            price.ExecuteNonQuery();
        }
        var template = rest.Count > 0 ? rest[0].Call : shown[0].Call;
        using var insert = Command(connection, transaction, """
            INSERT INTO calls (turn, tab_id, session_id, timestamp, seq, message_id, agent, agent_type, model, input, output, cache_read,
                               write_5m, write_1h, web_searches, web_fetches, kind, cost_usd, source, machine)
            VALUES ($turn, $tabId, $sessionId, $timestamp, $seq, NULL, NULL, NULL, $model, $input, $output, $cacheRead,
                    $write5m, $write1h, 0, 0, $kind, $costUsd, $source, $machine)
            """);
        foreach (var call in shared.Skip(shown.Count))
        {
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$turn", turn);
            insert.Parameters.AddWithValue("$tabId", template.TabId);
            insert.Parameters.AddWithValue("$sessionId", (object?)template.SessionId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$timestamp", call.At.ToUnixTimeMilliseconds());
            insert.Parameters.AddWithValue("$seq", call.Seq);
            insert.Parameters.AddWithValue("$model", call.Model);
            insert.Parameters.AddWithValue("$input", call.Tokens.Input);
            insert.Parameters.AddWithValue("$output", call.Tokens.Output);
            insert.Parameters.AddWithValue("$cacheRead", call.Tokens.CacheRead);
            insert.Parameters.AddWithValue("$write5m", call.Tokens.Write5m);
            insert.Parameters.AddWithValue("$write1h", call.Tokens.Write1h);
            insert.Parameters.AddWithValue("$kind", (int)call.Kind);
            insert.Parameters.AddWithValue("$costUsd", call.CostUsd);
            insert.Parameters.AddWithValue("$source", (int)template.Source);
            insert.Parameters.AddWithValue("$machine", (object?)template.Machine ?? DBNull.Value);
            insert.ExecuteNonQuery();
        }
        return true;
    }

    /// <summary>The turn's calls in order, each with its row's id.</summary>
    private static List<(long Id, CallRecord Call)> ReadCalls(SqliteConnection connection, SqliteTransaction transaction, string turn)
    {
        using var read = Command(connection, transaction, """
            SELECT id, tab_id, session_id, timestamp, seq, message_id, agent, agent_type, model, input, output, cache_read, write_5m, write_1h,
                   web_searches, web_fetches, kind, cost_usd, source, machine
            FROM calls WHERE turn = $turn ORDER BY seq
            """);
        read.Parameters.AddWithValue("$turn", turn);
        using var reader = read.ExecuteReader();
        var calls = new List<(long, CallRecord)>();
        while (reader.Read())
        {
            calls.Add((reader.GetInt64(0), new CallRecord(turn, reader.GetString(1), Text(reader, 2), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)),
                reader.GetInt32(4), Text(reader, 5), Text(reader, 6), Text(reader, 7), reader.GetString(8), reader.GetInt64(9), reader.GetInt64(10),
                reader.GetInt64(11), reader.GetInt64(12), reader.GetInt64(13), reader.GetInt32(14), reader.GetInt32(15), (CallKind)reader.GetInt32(16),
                reader.GetDouble(17), (CallSource)reader.GetInt32(18))
            {
                Machine = Text(reader, 19),
            }));
        }
        return calls;
    }

    /// <summary>What the turn's records say it spent by model, and when it ended.</summary>
    private static (ModelUsageTotals Usage, DateTimeOffset End) ReadRecords(SqliteConnection connection, SqliteTransaction transaction, string turn)
    {
        using var read = Command(connection, transaction, "SELECT model, input, output, cache_write, cache_read, cost_usd, timestamp FROM turns WHERE turn = $turn");
        read.Parameters.AddWithValue("$turn", turn);
        using var reader = read.ExecuteReader();
        var models = new Dictionary<string, UsageCounts>(StringComparer.Ordinal);
        var end = DateTimeOffset.MinValue;
        while (reader.Read())
        {
            var counts = new UsageCounts(reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4), reader.GetDouble(5));
            models[reader.GetString(0)] = models.TryGetValue(reader.GetString(0), out var before)
                ? new UsageCounts(before.Input + counts.Input, before.Output + counts.Output, before.CacheWrite + counts.CacheWrite, before.CacheRead + counts.CacheRead,
                    before.CostUsd + counts.CostUsd)
                : counts;
            var at = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6));
            end = at > end ? at : end;
        }
        return (models.Count == 0 ? ModelUsageTotals.Empty : new ModelUsageTotals(models), end);
    }

    private static ModelCall ModelCallOf(CallRecord c) => new(c.Seq, c.MessageId, c.Agent, c.AgentType, c.Model, c.Timestamp,
        new CallTokens(c.Input, c.Output, c.CacheRead, c.Write5m, c.Write1h), c.WebSearches, c.WebFetches, c.Kind, c.CostUsd);

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static string? Text(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
