# Linter fixtures

Static YAML used by the WorkflowLint tests. These files are never executed: GitHub only runs workflows stored directly in `.github/workflows/` at the repository root, and the tests only read them as text.

- `safe/` follows every rule. The linter must report nothing.
- `misconfigured/` is deliberately insecure. The linter must flag every rule. Do not copy these files into a real repository.
