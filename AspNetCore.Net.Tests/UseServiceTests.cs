namespace AspNetCore.Net.Tests;

using Microsoft.AspNetCore.Builder;

public sealed class UseServiceTests
{
    [Fact]
    public void DefaultOrder_IsZero()
    {
        var sut = new TestUseService();

        Assert.Equal(0, sut.Order);
    }

    [Fact]
    public void UseServices_DoesNothing_ByDefault()
    {
        var sut = new TestUseService();

        sut.UseServices(null!);
    }

    [Fact]
    public void UseServicesAsync_CallsUseServices_AndReturnsCompletedTask()
    {
        var sut = new TestUseService();
        bool useServicesCalled = false;
        sut.UseServicesCallback = () => useServicesCalled = true;

        var task = sut.UseServicesAsync(null!);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.True(useServicesCalled);
    }

    [Fact]
    public void ImplementsIUseService()
    {
        var sut = new TestUseService();

        Assert.IsAssignableFrom<IUseService>(sut);
    }

    [Fact]
    public void CanSetCustomOrder()
    {
        var sut = new TestUseServiceWithCustomOrder();

        Assert.Equal(5, sut.Order);
    }

    private sealed class TestUseService : UseService
    {
        public Action? UseServicesCallback { get; set; }

        public override void UseServices(WebApplication application) =>
            UseServicesCallback?.Invoke();
    }

    private sealed class TestUseServiceWithCustomOrder : UseService
    {
        public override int Order => 5;
    }
}
