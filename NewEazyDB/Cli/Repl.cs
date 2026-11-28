using NewEazyDB.Sql.Execution;
using NewEazyDB.Sql.Metadata;
using NewEazyDB.Sql.Parsing;

namespace NewEazyDB.Cli;

public sealed class Repl
{
    private readonly Executor _executor;
    private readonly Catalog _catalog;

    public Repl(Executor executor, Catalog catalog)
    {
        _executor = executor;
        _catalog = catalog;
    }

    public void Run()
    {
        PrintBanner();
        while (true)
        {
            Console.Write("db> ");
            var line = Console.ReadLine();
            if (line is null) break;
            line = line.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith('.'))
            {
                if (!HandleCommand(line)) return;
                continue;
            }

            try
            {
                var stmt = Parser.Parse(line);
                var result = _executor.Execute(stmt);
                PrintResult(result);
            }
            catch (SqlParseException ex)
            {
                Console.WriteLine($"Parse error: {ex.Message}");
            }
            catch (SqlExecutionException ex)
            {
                Console.WriteLine($"Error: {ex.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Internal error: {ex.Message}");
            }
        }
    }

    private bool HandleCommand(string line)
    {
        switch (line)
        {
            case ".exit":
                return false;
            case ".tables":
                var tables = _catalog.ListTables().OrderBy(n => n).ToArray();
                if (tables.Length == 0) Console.WriteLine("(no tables)");
                else foreach (var t in tables) Console.WriteLine(t);
                return true;
            case ".help":
                Console.WriteLine("Commands: .exit  .tables  .help");
                return true;
            default:
                Console.WriteLine($"Unknown command: {line}");
                return true;
        }
    }

    private static void PrintResult(ResultSet result)
    {
        if (result.Message is not null)
        {
            Console.WriteLine(result.Message);
            return;
        }

        if (result.Rows.Count == 0)
        {
            Console.WriteLine("(0 rows)");
            return;
        }

        // Compute column widths.
        var widths = new int[result.ColumnNames.Count];
        for (var i = 0; i < result.ColumnNames.Count; i++)
            widths[i] = result.ColumnNames[i].Length;

        foreach (var row in result.Rows)
            for (var i = 0; i < row.Count; i++)
                widths[i] = Math.Max(widths[i], FormatValue(row[i]).Length);

        // Header.
        var header = string.Join("  ", result.ColumnNames.Select((name, i) => name.PadRight(widths[i])));
        Console.WriteLine(header);
        Console.WriteLine(new string('-', header.Length));

        // Rows.
        foreach (var row in result.Rows)
        {
            var line = string.Join("  ", row.Values.Select((v, i) => FormatValue(v).PadRight(widths[i])));
            Console.WriteLine(line);
        }

        Console.WriteLine($"({result.Rows.Count} row{(result.Rows.Count == 1 ? "" : "s")})");
    }

    private static string FormatValue(object value) => value switch
    {
        bool b => b ? "true" : "false",
        string s => s,
        null => "NULL",
        _ => value.ToString() ?? "",
    };

    private void PrintBanner()
    {
        Console.WriteLine("NewEazyDB — type .help for commands, .exit to quit.");
    }
}