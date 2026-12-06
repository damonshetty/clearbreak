using ClearBreak.Infrastructure.Eval;

var report = EvalRunner.Run();
var root = EvalPaths.FindRepoRoot();
if (root is not null)
{
    EvalRunner.Write(report, Path.Combine(root, "eval", "results", "latest.json"));
}

Console.WriteLine(EvalRunner.ToJson(report));
return report.Passed ? 0 : 1;
