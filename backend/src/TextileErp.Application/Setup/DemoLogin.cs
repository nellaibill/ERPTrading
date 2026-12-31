using TextileErp.Domain;

namespace TextileErp.Application.Setup;

/// <summary>
/// The demo shop's one-tap sign-in, demo / demo, filled in on the login screen. It is made only when the app runs as the
/// demo (Seed:DemoData) and the sample data is in the database, so a shop's own install never has it. While the app runs
/// as the demo nobody can change its password or details, disable it or delete it, so every visitor can use it.
/// </summary>
public sealed class DemoLogin(bool demoData)
{
    public const string Username = "demo";
    public const string Password = "demo";
    public const string FullName = "Demo User";
    public const string Locked = "The demo sign-in stays as it is, so every visitor can use it. Try this on another user.";

    /// <summary>The app runs as the demo shop (Seed:DemoData).</summary>
    public bool DemoData { get; } = demoData;

    /// <summary>True for the demo sign-in while the app runs as the demo. On a real shop a user called "demo" is an ordinary user.</summary>
    public bool IsProtected(User user) => DemoData && user.Username == Username;

    public void RefuseChange(User user)
    {
        if (IsProtected(user)) throw new DomainException(Locked);
    }
}

/// <param name="Demo">This is the demo shop: the login screen fills in the demo sign-in.</param>
public record LoginStatus(bool Demo);
