using Teahouse;

if (args is ["serve", ..]) {
    try {
        using var database = new Database(Database.DefaultPath);
        using var bell = new Bell();
        using var output = Console.OpenStandardOutput();
        new Serve(new Board(database, new Bells()), bell, Serve.Input(), output, ShellVerbs.Now).Run();
        return 0;
    } catch (Exception exception) {
        Log.Write(exception);
        Console.Error.WriteLine(exception.Message);
        return 1;
    }
}

return ShellVerbs.Run(args);
