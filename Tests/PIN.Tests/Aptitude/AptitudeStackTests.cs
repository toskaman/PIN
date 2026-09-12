using System.Collections.Generic;
using GameServer.Systems.Aptitude;
using Xunit;

namespace PIN.Tests.Aptitude;

public class AptitudeStackTests
{
    [Fact]
    public void TargetStack_PushAndPop_MaintainsLIFOOrder()
    {
        var stack = new Stack<AptitudeTargets>();
        var targets1 = new AptitudeTargets();
        var targets2 = new AptitudeTargets();

        stack.Push(targets1);
        stack.Push(targets2);

        Assert.Equal(2, stack.Count);
        Assert.Same(targets2, stack.Pop());
        Assert.Same(targets1, stack.Pop());
        Assert.Empty(stack);
    }

    [Fact]
    public void TargetStack_Peek_DoesNotRemoveElement()
    {
        var stack = new Stack<AptitudeTargets>();
        var targets = new AptitudeTargets();

        stack.Push(targets);

        Assert.Single(stack);
        Assert.Same(targets, stack.Peek());
        Assert.Single(stack);
    }
}
