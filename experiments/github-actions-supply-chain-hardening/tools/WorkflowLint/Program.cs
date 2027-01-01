// The IO edge. Everything under Core/, Yaml/, Shared/, Rules/, Linting/ and Reporting/ is pure:
// it takes values and returns values. Reading files and writing to the console only happens here
// and in FileSystem/WorkflowFileSource.cs.
using WorkflowLint.Core;
using WorkflowLint.FileSystem;
using WorkflowLint.Linting;
using WorkflowLint.Reporting;

if (args.Length == 0 || args.Any(a => a is "-h" or "--help"))
{
    Console.Error.WriteLine("usage: WorkflowLint <file-or-directory> [<file-or-directory> ...]");
    Console.Error.WriteLine("Scans *.yml and *.yaml files. Exit code 0 = no errors, 1 = errors found, 2 = bad arguments.");
    return 2;
}

var loads = args.Select(path => WorkflowFileSource.Load(path, Environment.CurrentDirectory)).ToList();

var problems = loads.SelectMany(load => load.Match<IEnumerable<string>>(ok: _ => [], error: message => [message])).ToList();
if (problems.Count > 0)
{
    problems.ForEach(Console.Error.WriteLine);
    return 2;
}

var report = Linter.Lint(loads.SelectMany(load => load.Match<IEnumerable<SourceFile>>(ok: files => files, error: _ => [])));

foreach (var line in ReportFormatter.Format(report))
{
    Console.WriteLine(line);
}

return report.ExitCode;
