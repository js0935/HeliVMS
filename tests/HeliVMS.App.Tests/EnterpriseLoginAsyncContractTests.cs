namespace HeliVMS.App.Tests;

/// <summary>
/// §67 企業登入（OIDC 遠端 JWKS／LDAP bind）不可在 UI 執行緒同步等待網路。
/// </summary>
public sealed class EnterpriseLoginAsyncContractTests
{
    private const string Code = "src/HeliVMS.App/LoginWindow.xaml.cs";

    [Fact]
    public void 企業登入的網路驗證不阻塞UI執行緒()
    {
        var source = SourceContract.Read(Code);

        var oidc = SourceContract.BodyOf(source, "OnOidcLoginClicked");
        Assert.Contains("private async void OnOidcLoginClicked(", source);
        Assert.Contains("await Task.Run(() => _enterprise.AuthenticateOidc(provider, token))", oidc);
        Assert.Contains("OidcLoginButton.IsEnabled = false;", oidc);
        Assert.Contains("OidcLoginButton.IsEnabled = true;", oidc);

        var ldap = SourceContract.BodyOf(source, "OnLdapLoginClicked");
        Assert.Contains("private async void OnLdapLoginClicked(", source);
        Assert.Contains("await Task.Run(", ldap);
        Assert.Contains("_enterprise.AuthenticateLdap(provider, username, password, new LdapClient())", ldap);
        Assert.Contains("LdapLoginButton.IsEnabled = false;", ldap);
        Assert.Contains("LdapLoginButton.IsEnabled = true;", ldap);
    }
}
