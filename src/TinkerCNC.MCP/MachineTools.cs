using TinkerCNC.Host.Notifications;

namespace TinkerCNC.MCP;

/// <summary>The machines the app knows, and the connection to each.</summary>
[McpServerToolType]
public sealed class MachineTools(Workspace workspace, MachineDirectory directory, MachineSessionManager sessions, DiscoveryService discovery, NotificationCenter notifications)
{
    [McpServerTool(Name = "list_machines", Title = "List the machines", ReadOnly = true, OpenWorld = false)]
    [Description("Lists the machines TinkerCNC knows: those that announce themselves on the network and those added by hand, each with its name, its address, whether it is online and whether the app is connected to it. Connects to nothing.")]
    public Task<CallToolResult> ListMachines() => workspace.Run(() =>
    {
        workspace.Looking(McpTexts.Of("Looking.Machines"));
        return new
        {
            machines = directory.All.Select(e => Answers.Listed(e, e.Address is null ? null : sessions.Find(e.Address))).ToList(),
            search = new { listening = directory.Discovery.Listening, problem = directory.Discovery.Error?.ToString() },
        };
    });

    [McpServerTool(Name = "get_machine", Title = "Read a machine's state", ReadOnly = true, OpenWorld = false)]
    [Description("Says what one machine is doing right now: the connection, the state it reports (Idle, Run, Hold, Alarm …), where the head is in machine and work coordinates, the tool in the spindle, the travel of its axes, and the line and share of a running program. Sends nothing to the machine.")]
    public Task<CallToolResult> GetMachine(
        [Description("The machine, by address (192.168.1.50:2222) or name.")] string machine) => workspace.Run(() =>
    {
        var session = workspace.Machine(machine);
        workspace.Looking(McpTexts.Of("Looking.Machine"), session.Address);
        return Answers.Status(session, notifications);
    });

    [McpServerTool(Name = "find_machine", Title = "Ask an address for a machine", ReadOnly = true, OpenWorld = false)]
    [Description("Asks one address on the network whether a machine answers there, and says its name and whether another program is connected to it. Use it before add_machine. A machine that answers shows in the list from then on, as one found on the network; nothing is stored, and nothing is connected to.")]
    public Task<CallToolResult> FindMachine(
        [Description("The address to ask: an IP address or host name, with or without the port (192.168.1.50 or 192.168.1.50:2222).")] string address,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        workspace.Looking(McpTexts.Of("Looking.Machines"));
        var host = TinkerCNC.Transport.TcpTransport.Parse(address).Host;
        var found = await discovery.QueryAsync(host, stop);
        return found is null
            ? new { answered = false, name = (string?)null, address = (string?)null, busy = (bool?)null }
            : new { answered = true, name = (string?)found.Name, address = (string?)found.ConnectAddress, busy = (bool?)found.Busy };
    });

    [OwnStep("Adds an entry to the list of machines; it connects to nothing and can be removed again.")]
    [McpServerTool(Name = "add_machine", Title = "Add a machine by its address", Destructive = false, OpenWorld = false)]
    [Description("Adds a machine to the list by its address, for one that does not announce itself on the network. A machine that is listed under the same name gets the new address. Connects to nothing.")]
    public Task<CallToolResult> AddMachine(
        [Description("The address: an IP address or host name, with or without the port (the port is 2222 when left out).")] string address,
        [Description("What to call the machine. Leave out to call it by its address.")] string? name = null) => workspace.Run(() =>
    {
        var added = directory.AddManual(address, name);
        workspace.Did(McpTexts.Of("Did.AddMachine", added.Name));
        return new { name = added.Name, address = added.Address };
    });

    [OwnStep("Takes an entry out of the list; the machine can be added again, and what belongs to it is kept.")]
    [McpServerTool(Name = "remove_machine", Title = "Remove a machine from the list", Destructive = true, OpenWorld = false)]
    [Description("Takes a machine that was added by hand out of the list. One that also announces itself on the network stays listed as found; one that is only found there cannot be removed. Its setups, queue and recordings are kept. The connection to it is not ended.")]
    public Task<CallToolResult> RemoveMachine(
        [Description("The machine, by address or name.")] string machine) => workspace.Run(() =>
    {
        var entry = Entry(machine);
        directory.Remove(entry);
        workspace.Did(McpTexts.Of("Did.RemoveMachine", entry.Name));
        return new { removed = entry.Name, still_listed = entry.Discovered };
    });

    [OwnStep("Opens the connection; the machine is only asked for its state and its settings.")]
    [McpServerTool(Name = "connect_machine", Title = "Connect to a machine", Destructive = false, OpenWorld = false)]
    [Description("Connects the app to a machine, so its state can be read and it can be worked with. A machine takes one connection at a time: another program that is connected to it loses nothing, but this one is refused. Moves nothing.")]
    public Task<CallToolResult> ConnectMachine(
        [Description("The machine, by address or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Machine(machine);
        await session.ConnectAsync(stop);
        workspace.Did(McpTexts.Of("Did.Connect"), session.Address);
        return new { name = session.Name, address = session.Address, connection = Answers.Connection(session) };
    });

    // The user's: the app stops watching a program that runs, and a bed cleaning it ends brings the head back.
    [UserStep]
    [McpServerTool(Name = "disconnect_machine", Title = "Disconnect from a machine", Destructive = false, OpenWorld = false)]
    [Description("Ends the app's connection to a machine. A program the machine is running goes on without the app watching, and the machine's queue waits. The air and a bed cleaning the app started are stopped first: the head then comes back, and a program the cleaning paused goes on." + UserStepAttribute.Note)]
    public Task<CallToolResult> DisconnectMachine(
        [Description("The machine, by address (192.168.1.50:2222) or name.")] string machine,
        CancellationToken stop = default) => workspace.Run(async () =>
    {
        var session = workspace.Connected(machine); // nobody is asked about a connection that is not there
        var step = McpTexts.Of("Did.Disconnect");
        await workspace.ConfirmAsync(step, stop, session.Address, wording: [McpTexts.Of("Ask.Disconnect")]);
        await session.DisconnectAsync();
        workspace.Did(step, session.Address);
        return new { name = session.Name, address = session.Address, connection = Answers.Connection(session) };
    });

    // The entry of the list itself, not the machine behind it: two entries can carry the same address under two names,
    // and the one that is named is meant. By an address, the one added by hand is.
    private MachineEntry Entry(string machine)
    {
        var asked = machine.Trim();
        bool Is(string? name) => string.Equals(name, asked, StringComparison.OrdinalIgnoreCase);
        return directory.All.FirstOrDefault(e => Is(e.Key))
            ?? directory.All.FirstOrDefault(e => Is(e.Name))
            ?? directory.All.Where(e => Is(e.Address)).OrderByDescending(e => e.Manual).FirstOrDefault()
            ?? throw new LocalizedException(McpTexts.Of("Machine.NotListed", workspace.Machine(machine).Name));
    }
}
