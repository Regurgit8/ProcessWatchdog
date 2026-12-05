# C# Native AOT Environment Guard
- Before attempting to compile, publish, or run tests on the C#/.NET application, you must forcefully kill any stale binaries or locked build processes.
- Always execute `taskkill /f /im ProcessWatchdog.exe` and `dotnet build-server shutdown` prior to a build tool call to prevent terminal state freezes.

# Files to Ignore
- Files in the "background/OLD" folder refer to finished features and/or resolved bugs and can be ignored.