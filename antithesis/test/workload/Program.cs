using RavenAntithesis;

// Entry point for every workload command. Test commands under /opt/antithesis/test/v1/main/
// invoke this binary with a subcommand.
//
// Process hygiene (the "No unexpected crashes: dotnet" default property watches this process):
// - an unhandled exception on any thread prints one line to stderr before the runtime ends the process
//   (a real crash still crashes; it is just no longer silent);
// - a faulted task nobody awaited (e.g. a client call Common.Bounded abandoned) prints one line and is
//   marked observed;
// - an exception escaping a command is printed and turned into exit code 1 (a visible failure) instead of
//   an unhandled-exception abort; Main always returns its exit code after flushing stdout and stderr.
// Every exception reaching one of these handlers is also appended (command, pid, UTC time, full exception with
// stack) to /ledger/errors/<command>-<pid>.txt and fsynced (Common.RecordError), so it can be read from the
// shared ledger volume when stderr can't.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    try
    {
        Console.Error.WriteLine($"{DateTime.UtcNow:O} workload: unhandled exception (terminating={e.IsTerminating}): " +
                                (e.ExceptionObject is Exception ex ? Common.Brief(ex) : e.ExceptionObject?.ToString()));
        Console.Error.Flush();
        if (e.ExceptionObject is Exception ex2)
            Common.RecordError("unhandled", ex2);
    }
    catch { /* never throw from the crash handler */ }
};
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    try
    {
        Console.Error.WriteLine($"{DateTime.UtcNow:O} workload: unobserved task exception: {Common.Brief(e.Exception.GetBaseException())}");
        Common.RecordError("unobserved-task", e.Exception);
    }
    catch { /* ignore */ }
    e.SetObserved();
};

var command = args.Length > 0 ? args[0] : "";
Common.Command = command.Length > 0 ? command : "none";
int code;
try
{
    code = await Dispatch(command, args);
}
catch (Exception e)
{
    Console.Error.WriteLine($"{DateTime.UtcNow:O} workload: command '{command}' failed: {Common.Brief(e)}");
    Console.Error.WriteLine(e);
    Common.RecordError("escaped-command", e);
    code = 1;
}
Console.Out.Flush();
Console.Error.Flush();
return code;

static async Task<int> Dispatch(string command, string[] args)
{
switch (command)
{
    case "setup":
        return await Setup.RunAsync();
    case "acked-writes-failover":
        return await AckedWritesWriter.RunAsync("failover");
    case "acked-writes-retry":
        return await AckedWritesWriter.RunAsync("retry");
    case "acked-writes-eventually":
        return await AckedWritesEventually.RunAsync();
    case "cluster-tx-failover":
        return await ClusterTxDriver.RunAsync("failover");
    case "cluster-tx-retry":
        return await ClusterTxDriver.RunAsync("retry");
    case "cluster-tx-eventually":
        return await ClusterTxEventually.RunAsync();
    case "cmpxchg-failover":
        return await CmpXchgDriver.RunAsync("failover");
    case "cmpxchg-retry":
        return await CmpXchgDriver.RunAsync("retry");
    case "cmpxchg-eventually":
        return await CmpXchgEventually.RunAsync();
    case "tx-groups-failover":
        return await TxGroupsDriver.RunAsync("failover");
    case "tx-groups-retry":
        return await TxGroupsDriver.RunAsync("retry");
    case "tx-groups-eventually":
        return await TxGroupsEventually.RunAsync();
    case "converge-failover":
        return await ConvergeDriver.RunAsync("failover");
    case "converge-pinned":
        return await ConvergeDriver.RunAsync("pinned");
    case "replicas-converge-eventually":
        return await ConvergeEventually.RunAsync();
    case "recovers-after-faults-eventually":
        return await RecoversEventually.RunAsync();
    default:
        Console.Error.WriteLine($"usage: Workload <command>; unknown command '{command}'");
        return 2;
}
}
