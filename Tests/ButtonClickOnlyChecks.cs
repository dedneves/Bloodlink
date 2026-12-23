using ULTRAKILL.Bloodlink.UI;

internal static partial class Program
{
    private static void ButtonClickOnlyChecks()
    {
        var button = new object();
        var outside = new object();
        var click = new PointerClickLatch<object>();
        Assert(!click.Observe(true), "holding the opening click cannot activate a terminal button");
        click.Press(button);
        Assert(click.Release(button, true) == null, "release of the opening click does not fire a button");
        Assert(click.Observe(false), "releasing the opening click arms pointer input");
        click.Press(button);
        Assert(click.Release(button, true) == button, "press and release on the same button delivers a click");
        Assert(click.Release(button, true) == null, "one release cannot deliver duplicate clicks");
        click.Press(button);
        Assert(click.Release(outside, true) == null, "releasing outside the pressed button cancels the click");
        click.Press(button);
        Assert(click.Release(button, false) == null, "dragging a scroll view cancels button activation");
        click.Press(null);
        Assert(click.Release(button, true) == null, "pressing empty space cannot click on release over a button");
        click.Press(button); click.Reset();
        Assert(click.Release(button, true) == null, "closing the panel clears any pending press");
        Assert(!click.Observe(true), "reopening while held waits for release");
        click.Observe(false);
        var delivered = 0;
        for (var index = 0; index < 2; index++)
        {
            click.Press(button);
            if (click.Release(button, true) != null) delivered++;
        }
        Assert(delivered == 2, "two distinct physical click sequences deliver exactly two activations");
    }
}
