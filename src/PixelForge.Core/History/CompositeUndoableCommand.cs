namespace PixelForge.Core.History;

/// <summary>
/// Groups multiple reversible commands into a single atomic undo/redo step.
/// Executes commands sequentially and undoes them in reverse order.
/// </summary>
public sealed class CompositeUndoableCommand : IUndoableCommand
{
    private readonly IReadOnlyList<IUndoableCommand> _commands;

    public string Description { get; }

    public CompositeUndoableCommand(string description, IReadOnlyList<IUndoableCommand> commands)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new ArgumentException("Description cannot be empty.", nameof(description));
        }

        ArgumentNullException.ThrowIfNull(commands);
        if (commands.Count == 0)
        {
            throw new ArgumentException("Composite command requires at least one child command.", nameof(commands));
        }

        Description = description;
        _commands = commands.ToArray();
    }

    public void Execute()
    {
        for (int i = 0; i < _commands.Count; i++)
        {
            _commands[i].Execute();
        }
    }

    public void Undo()
    {
        for (int i = _commands.Count - 1; i >= 0; i--)
        {
            _commands[i].Undo();
        }
    }
}
