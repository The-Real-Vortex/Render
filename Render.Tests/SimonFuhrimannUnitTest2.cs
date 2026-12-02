using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using Render.Server.Controllers;
using Render.Shared.Models;

namespace Render.Tests;

// Unit-Tests für den PostController. Der IPostService wird mit Moq gemockt,
// damit weder SQL Server noch Redis nötig sind und nur der Controller getestet wird.
public class SimonFuhrimannUnitTest2
{
    private readonly Mock<IPostService> _service = new();

    // Erstellt den Controller mit dem Mock. userId == null bedeutet "nicht eingeloggt".
    private PostController CreateController(string? userId = "42", bool isAdmin = false)
    {
        // Der Controller liest die Benutzer-ID aus den Claims des eingeloggten Users,
        // deshalb wird hier ein User mit den passenden Claims zusammengebaut.
        var claims = new List<Claim>();
        if (userId != null) claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));
        if (isAdmin) claims.Add(new Claim(ClaimTypes.Role, "Admin"));

        // AppDbContext wird von den getesteten Methoden nicht gebraucht, daher null.
        return new PostController(_service.Object, null!, Mock.Of<IMemoryCache>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims)) },
            },
        };
    }

    // CreatePostAsync: Eingeloggter User erstellt einen Post -> 200 OK mit dem Post vom Service.
    [Fact]
    public async Task CreatePost_Gueltig_GibtOk()
    {
        var dto = new CreatePostDto { Content = "Hallo" };
        var post = new PostResponseDto { Id = 1, Content = "Hallo" };
        _service.Setup(s => s.CreatePostAsync(dto, 42)).ReturnsAsync(post);

        var result = await CreateController().CreatePostAsync(dto);

        Assert.Same(post, Assert.IsType<OkObjectResult>(result.Result).Value);
    }

    // CreatePostAsync: Fehlende oder ungültige Benutzer-ID -> 401, der Service wird nie aufgerufen.
    [Theory]
    [InlineData(null)]          // nicht eingeloggt
    [InlineData("abc")]         // keine Zahl
    [InlineData("99999999999")] // Grenzwert: grösser als int.MaxValue
    public async Task CreatePost_UngueltigeUserId_GibtUnauthorized(string? userId)
    {
        var result = await CreateController(userId).CreatePostAsync(new CreatePostDto());

        Assert.IsType<UnauthorizedObjectResult>(result.Result);
        // It.IsAny = egal mit welchen Parametern: es darf gar kein Aufruf stattgefunden haben.
        _service.Verify(s => s.CreatePostAsync(It.IsAny<CreatePostDto>(), It.IsAny<int>()), Times.Never);
    }

    // CreatePostAsync: Service wirft einen Fehler -> 400 mit der Fehlermeldung.
    [Fact]
    public async Task CreatePost_ServiceFehler_GibtBadRequest()
    {
        _service.Setup(s => s.CreatePostAsync(It.IsAny<CreatePostDto>(), 42))
            .ThrowsAsync(new InvalidOperationException("Post ist leer"));

        var result = await CreateController().CreatePostAsync(new CreatePostDto { Content = "" });

        Assert.Equal("Post ist leer", Assert.IsType<BadRequestObjectResult>(result.Result).Value);
    }

    // GetPostByIdAsync: Ungültige und nicht existierende IDs -> 404.
    [Theory]
    [InlineData(0)]            // Grenzwert: erste ungültige ID
    [InlineData(-1)]           // negative ID
    [InlineData(int.MaxValue)] // Grenzwert: grösste mögliche ID
    public async Task GetPostById_NichtGefunden_GibtNotFound(int id)
    {
        _service.Setup(s => s.GetPostByIdAsync(id, 42)).ThrowsAsync(new InvalidOperationException());

        var result = await CreateController().GetPostByIdAsync(id);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    // GetPostByIdAsync: Nicht eingeloggt -> der Service bekommt null statt einer Benutzer-ID.
    [Fact]
    public async Task GetPostById_NichtEingeloggt_UebergibtNull()
    {
        _service.Setup(s => s.GetPostByIdAsync(7, null)).ReturnsAsync(new PostResponseDto { Id = 7 });

        var result = await CreateController(userId: null).GetPostByIdAsync(7);

        Assert.IsType<OkObjectResult>(result.Result);
        _service.Verify(s => s.GetPostByIdAsync(7, null), Times.Once);
    }

    // DeletePostAsync: User oder Admin löscht -> 200 OK, das Admin-Flag wird korrekt weitergegeben.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletePost_Erlaubt_GibtOk(bool isAdmin)
    {
        var result = await CreateController(isAdmin: isAdmin).DeletePostAsync(5);

        Assert.IsType<OkResult>(result);
        _service.Verify(s => s.DeletePostAsync(5, 42, isAdmin), Times.Once);
    }

    // DeletePostAsync: Jede Exception des Service wird in den passenden HTTP-Status übersetzt.
    [Fact]
    public async Task DeletePost_Fehlerfaelle()
    {
        // Fremder Post -> 403 Forbid
        _service.Setup(s => s.DeletePostAsync(1, 42, false)).ThrowsAsync(new UnauthorizedAccessException());
        Assert.IsType<ForbidResult>(await CreateController().DeletePostAsync(1));

        // Post existiert nicht -> 404 NotFound
        _service.Setup(s => s.DeletePostAsync(2, 42, false)).ThrowsAsync(new InvalidOperationException());
        Assert.IsType<NotFoundResult>(await CreateController().DeletePostAsync(2));

        // Nicht eingeloggt -> 401 Unauthorized
        Assert.IsType<UnauthorizedResult>(await CreateController(userId: null).DeletePostAsync(3));
    }
}
