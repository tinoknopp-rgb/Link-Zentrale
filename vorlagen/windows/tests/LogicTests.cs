using App;
using Xunit;

public class LogicTests
{
    [Fact] public void Version() { Assert.Equal(23, Logic.VersionOf("v1.23")); Assert.Equal(0, Logic.VersionOf("kaputt")); }
    [Fact] public void Titel()
    {
        Assert.Equal("[⭐ Bewertung ★★★★☆] Super", Logic.RatingTitle(4, " Super "));
        Assert.Equal("[🐞 Fehler] Fehler in {{APP}}", Logic.BugTitle(null));
    }
}
