namespace VigilanceSentinel.Services;

public enum Verbosity
{
    Quiet,
    Normal,
    Verbose
}

public sealed class ConsoleWriter
{
    public Verbosity Level { get; }

    public ConsoleWriter(Verbosity level)
    {
        Level = level;
    }

    public void Banner(string version)
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        Console.WriteLine($"Vigilance Sentinel v{version}");
        Console.WriteLine($"Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (local)");
        Console.WriteLine(new string('-', 50));
    }

    public void Info(string message)
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        Console.WriteLine($"  {message}");
    }

    public void Debug(string message)
    {
        if (Level != Verbosity.Verbose)
        {
            return;
        }

        Console.WriteLine($"  [debug] {message}");
    }

    public void SiteHeader(string siteName, int index, int total)
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        Console.WriteLine($"[{index}/{total}] Site: {siteName}");
    }

    public void CheckResult(Models.CheckResult result)
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        var symbol = result.Success ? "+" : "!";
        var status = result.Success ? "OK" : "FAIL";
        var detail = result.Message ?? "";

        if (result.ResponseTimeMs.HasValue)
        {
            detail = $"{result.ResponseTimeMs.Value}ms - {detail}";
        }

        Console.Write($"  [{symbol}] {result.CheckType,-20} {status,-4}");
        if (!string.IsNullOrEmpty(detail))
        {
            Console.Write($"  {detail}");
        }
        Console.WriteLine();
    }

    public void AlertStatus(string checkType, string message)
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        Console.WriteLine($"  [*] {checkType,-20} {message}");
    }

    public void AlertError(string checkType, string message)
    {
        Console.WriteLine($"  [!] {checkType,-20} {message}");
    }

    public void BlankLine()
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        Console.WriteLine();
    }

    public void Summary(bool anyError, bool anyFailure)
    {
        if (Level == Verbosity.Quiet)
        {
            return;
        }

        Console.WriteLine(new string('-', 50));
        if (anyError)
        {
            Console.WriteLine("Result: ERRORS occurred (exit code 2)");
        }
        else if (anyFailure)
        {
            Console.WriteLine("Result: Some checks FAILED (exit code 1)");
        }
        else
        {
            Console.WriteLine("Result: All checks passed (exit code 0)");
        }
        Console.WriteLine($"Finished at {DateTime.Now:yyyy-MM-dd HH:mm:ss} (local)");
    }

    public void Error(string message)
    {
        Console.Error.WriteLine($"  ERROR: {message}");
    }
}
