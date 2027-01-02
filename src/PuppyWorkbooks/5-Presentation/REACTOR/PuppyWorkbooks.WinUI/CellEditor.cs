using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using PuppyWorkbooks;

internal sealed class CellEditor
{
    public static Element BuildCellEditor(
        WorkCell cell,
        int index,
        Action<int, Action<WorkCell>> updateCell,
        string[] results)
    {
        return Factories.VStack(14,
                Factories.TextBlock($"Formula entry {index + 1}").FontSize(24).Bold(),
                Factories.TextBlock("Name").Foreground(Theme.SecondaryText),
                Factories.TextBox(cell.Name, value => updateCell(index, target => target.Name = value), "Cell name")
                    .AutomationName("Formula entry name"),
                Factories.TextBlock("Formula").Foreground(Theme.SecondaryText),
                Factories.TextBox(cell.Formula, value => updateCell(index, target => target.Formula = value),
                        "Enter a Power Fx formula")
                    .AutomationName("Formula")
                    .AcceptsReturn()
                    .TextWrapping(global::Microsoft.UI.Xaml.TextWrapping.Wrap)
                    .Height(180),
                Factories.TextBlock("Comments").Foreground(Theme.SecondaryText),
                Factories.TextBox(cell.Comments, value => updateCell(index, target => target.Comments = value),
                        "Notes about this formula")
                    .AutomationName("Comments")
                    .AcceptsReturn()
                    .TextWrapping(global::Microsoft.UI.Xaml.TextWrapping.Wrap)
                    .Height(96),
                Factories.TextBlock("Latest run").FontSize(18).Bold(),
                results.Length == 0
                    ? Factories.TextBlock("Run this worksheet to see formula results here.")
                        .Foreground(Theme.SecondaryText)
                    : Factories.VStack(4, results.Select((result, resultIndex) =>
                        Factories.TextBlock(result).WithKey(resultIndex.ToString())).ToArray()))
            .Padding(24)
            .Flex(1, basis: 0);
    }
}