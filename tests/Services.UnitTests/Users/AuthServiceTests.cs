using Moq;
using UsersService.Application.DataTransferObjects.Auth;
using UsersService.Application.Interfaces.Auth;
using UsersService.Application.Services;
using UsersService.Domain.Enums;
using UsersService.Domain.Models;
using UsersService.Domain.SystemExceptions;

namespace Services.UnitTests.Users;

public sealed class AuthServiceTests
{
    private const string Login = "sample-user";
    private const string Password = "sample-password";
    private const string StoredHash = "stored-hash";
    private readonly Mock<IUserRepository> _repository = new(MockBehavior.Strict);
    private readonly Mock<IPasswordHasher> _hasher = new(MockBehavior.Strict);
    private readonly Mock<IJwtTokenGenerator> _tokens = new(MockBehavior.Strict);
    private AuthService Service => new(_repository.Object, _hasher.Object, _tokens.Object);

    [Fact]
    public async Task RegisterAsync_StoresHashWithRequestedRole()
    {
        _hasher.Setup(hasher => hasher.Hash(Password)).Returns(StoredHash);
        _repository.Setup(repo => repo.TryCreateAsync(It.Is<User>(user =>
            user.Login == Login && user.PasswordHash == StoredHash && user.Role == UserRole.Admin), CancellationToken.None))
            .ReturnsAsync(true);

        await Service.RegisterAsync(new RegisterUserDto { Login = Login, Password = Password, Role = UserRole.Admin }, CancellationToken.None);

        _repository.Verify(repo => repo.TryCreateAsync(It.IsAny<User>(), CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_RejectsDuplicateLogin()
    {
        _hasher.Setup(hasher => hasher.Hash(Password)).Returns(StoredHash);
        _repository.Setup(repo => repo.TryCreateAsync(It.IsAny<User>(), CancellationToken.None)).ReturnsAsync(false);

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.RegisterAsync(new RegisterUserDto { Login = Login, Password = Password }, CancellationToken.None));

        Assert.Equal(nameof(RegisterUserDto.Login), error.PropertyName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task RegisterAsync_RejectsBlankPasswordBeforeHashing(string password)
    {
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.RegisterAsync(new RegisterUserDto { Login = Login, Password = password }, CancellationToken.None));

        Assert.Equal(nameof(RegisterUserDto.Password), error.PropertyName);
        _hasher.VerifyNoOtherCalls();
        _repository.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoginAsync_ReturnsSameErrorForUnknownLoginAndWrongPassword(bool userExists)
    {
        var user = userExists ? User.Create(Login, StoredHash) : null;
        _repository.Setup(repo => repo.FindByLoginAsync(Login, CancellationToken.None)).ReturnsAsync(user);
        if (userExists)
            _hasher.Setup(hasher => hasher.Verify(Password, StoredHash)).Returns(PasswordVerification.Failed);

        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.LoginAsync(new LoginDto { Login = Login, Password = Password }, CancellationToken.None));

        Assert.Equal("Invalid login or password.", error.Message);
        _tokens.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(PasswordVerification.Success)]
    [InlineData(PasswordVerification.SuccessRehashNeeded)]
    public async Task LoginAsync_UpdatesHashOnlyWhenRequestedAndReturnsToken(PasswordVerification verification)
    {
        var user = User.Create(Login, StoredHash);
        _repository.Setup(repo => repo.FindByLoginAsync(Login, CancellationToken.None)).ReturnsAsync(user);
        _hasher.Setup(hasher => hasher.Verify(Password, StoredHash)).Returns(verification);
        _tokens.Setup(tokens => tokens.Generate(user)).Returns("test-token");
        if (verification == PasswordVerification.SuccessRehashNeeded)
        {
            _hasher.Setup(hasher => hasher.Hash(Password)).Returns("upgraded-hash");
            _repository.Setup(repo => repo.UpdatePasswordHashAsync(user.Id, StoredHash, "upgraded-hash", CancellationToken.None))
                .Returns(Task.CompletedTask);
        }

        var result = await Service.LoginAsync(new LoginDto { Login = Login, Password = Password }, CancellationToken.None);

        Assert.Equal("test-token", result.Token);
        _repository.Verify(repo => repo.UpdatePasswordHashAsync(user.Id, StoredHash, "upgraded-hash", CancellationToken.None),
            verification == PasswordVerification.SuccessRehashNeeded ? Times.Once() : Times.Never());
    }
}
