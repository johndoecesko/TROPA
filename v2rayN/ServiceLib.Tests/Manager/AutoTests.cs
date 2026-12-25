using ServiceLib.Manager;
using ServiceLib.ViewModels;

namespace ServiceLib.Tests.Manager;

public class AutoTests
{
    [Test]
    public async Task PortStates()
    {
        await NetworkCheck.Port(1234, false, [1234]).Contains("занят").Should().BeTrue();
        await NetworkCheck.Port(1234, true, [1234]).Contains("прокси").Should().BeTrue();
        await NetworkCheck.Port(1234, false, []).Contains("свободен").Should().BeTrue();
        await NetworkCheck.Port(1234, true, []).Contains("не слушается").Should().BeTrue();
    }
}
