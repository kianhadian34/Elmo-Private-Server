namespace ElmoSimulator.Command;

public interface ICommand
{
    void Execute(CommandContext context);
}
