namespace SeekAndDecode.App.Services;

/// <summary>Shows an error to the user inside the main window. Always called on the UI thread.</summary>
public interface IErrorPresenter
{
    void ShowError(string title, string message);
}
