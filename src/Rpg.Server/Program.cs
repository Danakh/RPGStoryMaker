using Rpg.Server;

var builder = WebApplication.CreateBuilder(args);

// Administration commands (database, invitations) instead of running the server.
if (ServerCommands.IsCommand(args))
    return ServerCommands.Run(args, builder.Configuration, builder.Environment);

ServerApplication.Build(builder).Run();
return 0;

/// <summary>Entry point, visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
