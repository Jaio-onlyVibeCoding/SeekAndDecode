namespace SeekAndDecode.Core.Tests;

public class ProductInfoTests
{
    [Fact]
    public void Data_folder_name_has_no_spaces_or_invalid_path_chars()
    {
        Assert.DoesNotContain(' ', ProductInfo.DataFolderName);
        Assert.Equal(-1, ProductInfo.DataFolderName.IndexOfAny(Path.GetInvalidFileNameChars()));
    }
}
