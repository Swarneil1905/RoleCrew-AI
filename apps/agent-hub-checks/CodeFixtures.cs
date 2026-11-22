using LocalMind.AgentHub.Core;

/// <summary>Scripted runtimes and a disposable repository for the Day 7 checks and the native demonstration. Nothing here is a real runtime; the version string says so.</summary>
internal static class CodeFixtures
{
    private static string Lines(params string[] l) => string.Join("\r\n", l) + "\r\n";

    /// <summary>
    /// A batch-file stand-in for a coding runtime. Prompt lines it understands: <c>FAKE complete|fail|hang|noterminal</c>, <c>WRITE file text</c>, <c>SHOWENV file</c>.
    /// </summary>
    public static string Runtime(string dir, string kind, bool signedIn = true)
    {
        Directory.CreateDirectory(dir);
        bool claude = kind == "claude";
        string path = Path.Combine(dir, $"fixture-{kind}.cmd");
        string tool = claude ? "echo {\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Write\"}]}}" : "echo {\"type\":\"item.completed\",\"item\":{\"type\":\"file_change\"}}";
        string init = claude ? "echo {\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"sess-fixture\"}" : "echo {\"type\":\"thread.started\",\"thread_id\":\"thr-fixture\"}";
        string ok = claude ? "echo {\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,\"result\":\"done\",\"total_cost_usd\":0}" : "echo {\"type\":\"turn.completed\"}";
        string bad = claude ? "echo {\"type\":\"result\",\"subtype\":\"error\",\"is_error\":true,\"result\":\"scripted failure\"}" : "echo {\"type\":\"turn.failed\",\"message\":\"scripted failure\"}";
        string[] head = claude
            ?
            [
                "if \"%~1\"==\"--version\" (echo fixture-claude 1.0 [scripted runtime fixture, not Claude Code] & exit /b 0)",
                "if \"%~1\"==\"--help\" (echo --print --output-format --allowedTools --permission-mode --strict-mcp-config --plugin-dir --disallowedTools & exit /b 0)",
                signedIn ? "if \"%~1\"==\"auth\" (echo {\"loggedIn\":true,\"authMethod\":\"fixture\",\"subscriptionType\":\"none\"} & exit /b 0)" : "if \"%~1\"==\"auth\" (echo {\"loggedIn\":false} & exit /b 1)",
            ]
            :
            [
                "if \"%~1\"==\"--version\" (echo fixture-codex 0.0 [scripted runtime fixture, not Codex] & exit /b 0)",
                "if \"%~1\"==\"exec\" if \"%~2\"==\"--help\" (echo exec --json --sandbox --ephemeral --cd --ignore-user-config & exit /b 0)",
                signedIn ? "if \"%~1\"==\"login\" (echo Logged in using fixture & exit /b 0)" : "if \"%~1\"==\"login\" (echo Not logged in & exit /b 1)",
            ];
        File.WriteAllText(path, Lines(["@echo off", "setlocal EnableDelayedExpansion", .. head,
            "set \"MODE=complete\"",
            "for /f \"usebackq tokens=1,2,*\" %%a in (`findstr /b \"FAKE WRITE SHOWENV PEEK\"`) do (",
            "  if \"%%a\"==\"FAKE\" set \"MODE=%%b\"",
            "  if \"%%a\"==\"WRITE\" if not \"!MODE!\"==\"hang\" (>\"%%b\" echo %%c)",
            "  if \"%%a\"==\"WRITE\" if not \"!MODE!\"==\"hang\" (" + tool + ")",
            "  if \"%%a\"==\"PEEK\" (type \"%%c\" >\"%%b\" 2>&1)",
            "  if \"%%a\"==\"SHOWENV\" (>\"%%b\" echo profile=%USERPROFILE% canary=%AGENTHUB_CANARY%)",
            ")",
            init,
            "if \"!MODE!\"==\"hang\" for /l %%i in (1,1,2000000000) do @rem",
            "if \"!MODE!\"==\"noterminal\" exit /b 0",
            "if \"!MODE!\"==\"fail\" (" + bad + " & exit /b 1)",
            ok,
            "exit /b 0"]));
        return path;
    }

    public static string Repo(string dir)
    {
        Directory.CreateDirectory(dir);
        CodeWork.Git(dir, ["init", "-q", "-b", "main"]);
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "owner notes\n");
        File.WriteAllText(Path.Combine(dir, "app.txt"), "line one\nline two\n");
        CodeWork.Git(dir, ["add", "-A"]); CodeWork.Git(dir, ["commit", "-q", "-m", "base"]);
        return dir;
    }

    public static CliRuntime Scripted(string kind, string dir, CodeWork work, bool signedIn = true)
    {
        string cmd = Runtime(Path.Combine(dir, "runtimes"), kind, signedIn);
        var loc = CliRuntime.Locate(kind, cmd)!.Value;
        return new CliRuntime(kind, loc.Exe, loc.Prefix, Path.Combine(work.Root, "profiles"), [Path.GetDirectoryName(cmd)!]);
    }
}
