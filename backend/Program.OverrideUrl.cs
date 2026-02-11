using System;

// This partial Program static constructor runs before the generated top-level Program entrypoint
// and sets the ASPNETCORE_URLS env var so the app always binds to http://localhost:5000.
public static partial class Program
{
    static Program()
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://localhost:5000");
    }
}
