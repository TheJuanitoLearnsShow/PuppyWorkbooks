using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class FileSystemInputDataProvider : ExternalDataProvider
{
    public FileSystemInputDataProvider(string directoryPath, bool addFileSize, bool addCreatedOnDate,
        bool addLastModifiedDate, string mask = "*")
        : base(new FileSystemInputProvider(directoryPath, addFileSize, addCreatedOnDate, addLastModifiedDate, mask),
            true)
    {
    }

    public FileSystemInputDataProvider(FileSystemInputProviderOptions options)
        : base(new FileSystemInputProvider(options), true)
    {
    }
}