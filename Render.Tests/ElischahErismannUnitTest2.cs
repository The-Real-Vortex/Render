using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Render.Server.Controllers;
using Render.Server.Services;
using Render.Shared.Models;

namespace Render.Tests;

// Unit-Tests für den UserController. IUserService und IWebHostEnvironment werden mit Moq
// gemockt, damit weder Datenbank noch Webserver nötig sind und nur der Controller getestet wird.
public class ElischahErismannUnitTest2
{
    private readonly Mock<IUserService> _service = new();
    private readonly Mock<IWebHostEnvironment> _env = new();

    // AppDbContext wird von den getesteten Methoden nicht gebraucht, daher null.
    private UserController CreateController() => new(_service.Object, null!, _env.Object);

    // Register: Gültige Daten -> 200 OK mit dem neuen User vom Service.
    [Fact]
    public async Task Register_Gueltig_GibtOk()
    {
        var dto = new RegisterUserDto { Username = "anna", Email = "anna@test.ch", Password = "geheim1" };
        var user = new UserResponseDto { Id = 1, Username = "anna" };
        _service.Setup(s => s.RegisterAsync(dto)).ReturnsAsync(user);

        var result = await CreateController().Register(dto);

        Assert.Same(user, Assert.IsType<OkObjectResult>(result.Result).Value);
        _service.Verify(s => s.RegisterAsync(dto), Times.Once);
    }

    // Register: Service lehnt ab (z. B. Benutzername vergeben) -> 400 mit der Fehlermeldung.
    [Fact]
    public async Task Register_ServiceFehler_GibtBadRequest()
    {
        _service.Setup(s => s.RegisterAsync(It.IsAny<RegisterUserDto>()))
            .ThrowsAsync(new InvalidOperationException("Username bereits vergeben"));

        var result = await CreateController().Register(new RegisterUserDto { Username = "anna" });

        Assert.Equal("Username bereits vergeben", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    // Login: Falsches Passwort -> 400. Der Fehler kommt vor dem Einloggen, daher kein Cookie nötig.
    [Fact]
    public async Task Login_FalschesPasswort_GibtBadRequest()
    {
        _service.Setup(s => s.LoginAsync(It.IsAny<LoginUserDto>()))
            .ThrowsAsync(new InvalidOperationException("Ungültige Anmeldedaten"));

        var result = await CreateController().Login(new LoginUserDto { Email = "anna@test.ch", Password = "falsch" });

        Assert.Equal("Ungültige Anmeldedaten", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    // CheckUsername: Gibt genau das zurück, was der Service meldet – auch für Grenzwerte.
    [Theory]
    [InlineData("anna", true)]                // vergeben
    [InlineData("neu", false)]                // frei
    [InlineData("", false)]                   // Grenzwert: leerer String
    [InlineData("   ", false)]                // nur Leerzeichen
    public async Task CheckUsername_GibtServiceResultatZurueck(string username, bool vergeben)
    {
        _service.Setup(s => s.IsUsernameTaken(username)).ReturnsAsync(vergeben);

        Assert.Equal(vergeben, await CreateController().CheckUsername(username));
        // Der Benutzername muss unverändert (nicht getrimmt o. ä.) an den Service gehen.
        _service.Verify(s => s.IsUsernameTaken(username), Times.Once);
    }

    // CheckEmail: Vergebene E-Mail -> true, unbekannte oder ungültige -> false.
    [Theory]
    [InlineData("anna@test.ch", true)]
    [InlineData("neu@test.ch", false)]
    [InlineData("keine-email", false)] // Fehlerwert: kein gültiges Format
    public async Task CheckEmail_GibtServiceResultatZurueck(string email, bool vergeben)
    {
        _service.Setup(s => s.IsEmailTaken(email)).ReturnsAsync(vergeben);

        Assert.Equal(vergeben, await CreateController().CheckEmail(email));
    }

    // MakeAdmin: Ausserhalb der Entwicklungsumgebung -> 403 Forbid, die DB wird nicht angefasst.
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task MakeAdmin_NichtDevelopment_GibtForbid(string umgebung)
    {
        // IsDevelopment() liest nur EnvironmentName, deshalb reicht es, diesen Wert zu mocken.
        _env.Setup(e => e.EnvironmentName).Returns(umgebung);

        var result = await CreateController().MakeAdmin("anna");

        Assert.IsType<ForbidResult>(result);
    }

    // GetAuthenticationProperties: "Angemeldet bleiben" steuert, ob das Login-Cookie bestehen bleibt.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetAuthenticationProperties_SetztRememberMe(bool rememberMe)
    {
        var props = CreateController().GetAuthenticationProperties(rememberMe);

        Assert.Equal(rememberMe, props.IsPersistent);
        // Das Cookie läuft nach 14 Tagen ab (kleine Toleranz, da die Zeit beim Test weiterläuft).
        Assert.InRange(props.ExpiresUtc!.Value, DateTimeOffset.UtcNow.AddDays(14).AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(14));
    }
}
