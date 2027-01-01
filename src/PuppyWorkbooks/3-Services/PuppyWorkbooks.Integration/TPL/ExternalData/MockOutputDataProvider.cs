using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class MockOutputDataProvider : ExternalDataProvider
{
    public MockOutputDataProvider() : base(new MockOutputProvider())
    {
    }
}