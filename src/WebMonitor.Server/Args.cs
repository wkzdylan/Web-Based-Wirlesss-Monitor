namespace WebMonitor.Server;

public static class Args
{
    public static string? GetValue(string[] args, string key)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (i + 1 >= args.Length)
                return null;
            return args[i + 1];
        }
        return null;
    }
}

