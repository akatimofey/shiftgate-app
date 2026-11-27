using System.Text;
using System.Text.Json;

if (args is ["--test-hold-stdout-open", string ready])
{
    File.WriteAllText(ready, "started");
    using var stop = new ManualResetEventSlim();
    stop.Wait();
}

// Prints the arguments exactly as the Windows CRT / CommandLineToArgvW rules split them (the rules Chrome uses).
Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.Out.Write(JsonSerializer.Serialize(args));
return 0;
