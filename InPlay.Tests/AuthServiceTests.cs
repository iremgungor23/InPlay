using InPlay.Services;

namespace InPlay.Tests;

/// <summary>Registration, login and e-mail verification rules (Section 3.3.1).</summary>
public class AuthServiceTests
{
    [Fact]
    public void Register_WithNonUniversityEmail_IsRejected()
    {
        var t = new TestHelper();
        var (result, _) = t.Auth.RegisterUser("Ali", "Yilmaz", "ali@gmail.com", "password1", new[] { 1 });
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Register_WithShortPassword_IsRejected()
    {
        var t = new TestHelper();
        var (result, _) = t.Auth.RegisterUser("Ali", "Yilmaz", "ali@isik.edu.tr", "abc12", new[] { 1 });
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Register_WithPasswordWithoutNumber_IsRejected()
    {
        var t = new TestHelper();
        var (result, _) = t.Auth.RegisterUser("Ali", "Yilmaz", "ali@isik.edu.tr", "passwordonly", new[] { 1 });
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Register_WithValidData_StoresHashedPasswordAndPreferences()
    {
        var t = new TestHelper();
        var (result, user) = t.Auth.RegisterUser("Ali", "Yilmaz", "Ali@ISIK.edu.tr", "password1", new[] { 1, 2 });
        Assert.True(result.Succeeded);
        Assert.NotNull(user);
        Assert.Equal("ali@isik.edu.tr", user!.Email);          // e-mail is stored in lowercase
        Assert.NotEqual("password1", user.PasswordHash);       // password is not stored as plain text
        Assert.False(user.EmailVerified);
        Assert.Equal(2, t.Db.SportPreferences.Count(p => p.UserId == user.UserId));
    }

    [Fact]
    public void Register_WithEmailOfVerifiedAccount_IsRejected()
    {
        var t = new TestHelper();
        t.AddUser("Ali Yilmaz");                                // ali.yilmaz@isik.edu.tr, verified
        var (result, _) = t.Auth.RegisterUser("Ali", "Yilmaz", "ali.yilmaz@isik.edu.tr", "password1", new[] { 1 });
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Login_BeforeEmailVerification_IsRejected()
    {
        var t = new TestHelper();
        t.Auth.RegisterUser("Ali", "Yilmaz", "ali@isik.edu.tr", "password1", new[] { 1 });
        var (result, _) = t.Auth.LoginUser("ali@isik.edu.tr", "password1");
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void VerifyEmailCode_WithCorrectCode_VerifiesAccountAndAllowsLogin()
    {
        var t = new TestHelper();
        var (_, user) = t.Auth.RegisterUser("Ali", "Yilmaz", "ali@isik.edu.tr", "password1", new[] { 1 });
        var (_, code) = t.Auth.CreateVerificationCode(user!);
        Assert.Equal(6, code!.Length);

        var (verify, _) = t.Auth.VerifyEmailCode("ali@isik.edu.tr", code);
        Assert.True(verify.Succeeded);
        Assert.True(t.Auth.LoginUser("ali@isik.edu.tr", "password1").result.Succeeded);
    }

    [Fact]
    public void VerifyEmailCode_AfterFiveWrongAttempts_IsBlocked()
    {
        var t = new TestHelper();
        var (_, user) = t.Auth.RegisterUser("Ali", "Yilmaz", "ali@isik.edu.tr", "password1", new[] { 1 });
        var (_, code) = t.Auth.CreateVerificationCode(user!);
        var wrong = code == "000000" ? "111111" : "000000";
        for (int i = 0; i < 5; i++) t.Auth.VerifyEmailCode("ali@isik.edu.tr", wrong);

        // even the correct code does not work any more – a new code must be requested
        var (result, _) = t.Auth.VerifyEmailCode("ali@isik.edu.tr", code);
        Assert.False(result.Succeeded);
    }
}
