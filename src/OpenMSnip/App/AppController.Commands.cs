using OpenMSnip.Controls;
using OpenMSnip.Core;
using OpenMSnip.Services;

namespace OpenMSnip;

/// <summary>Commands that come from the command line, from a second start of the program or from a link.</summary>
public sealed partial class AppController
{
    public void Execute(StartCommand command)
    {
        switch (command)
        {
            case StartCommand.Home { Hidden: true }: MainBar.OpenHidden(); break;
            case StartCommand.Home home: MainBar.Open(activate: !home.Quiet); break;
            case StartCommand.Settings: ShowSettings(); break;
            case StartCommand.Idle: break;
            case StartCommand.Run run: Run(run.Action); break;
        }
    }

    /// <summary>Does what a message asks for if it is one of the known commands.</summary>
    internal void Receive(string[] message)
    {
        if (StartCommands.Read(message, LinkScheme.IsEnabled) is { } command) Execute(command);
        else Log.Warn("start", "Ignored an unknown command of another start");
    }

    /// <summary>Lets later starts of the program and links reach this one.</summary>
    public void Listen() => _ = Task.Run(() => CommandPipe.ServeAsync(CommandPipe.Name, message => Ui.Post(() => Receive(message)), CancellationToken.None));
}
