namespace AdaletVPN.Core;

// Kept independent of native pointers so retry prevention can be verified offline.
public sealed class AuthFormPolicy
{
    private bool pinUsed, loginUsed;
    public IReadOnlyDictionary<string, string> Answer(string authId, bool rejected, string banner,
        IReadOnlyList<(string Name, int Type)> options, Credentials credentials)
    {
        if (authId == "pkcs11_pin")
        {
            if (rejected || pinUsed) throw new VpnException("pin_rejected");
            if (banner.Length > 0) throw new VpnException("pin_warning");
            if (options.Count != 1 || options[0] != ("pkcs11_pin", 2)) throw new VpnException("unsupported_form");
            pinUsed = true;
            return new Dictionary<string, string> { ["pkcs11_pin"] = credentials.Pin };
        }
        if (rejected || loginUsed) throw new VpnException("login_rejected");
        if (options.Count != 2 || !options.Contains(("username", 1)) || !options.Contains(("password", 2)))
            throw new VpnException("unsupported_form");
        loginUsed = true;
        return new Dictionary<string, string> { ["username"] = credentials.Username, ["password"] = credentials.Password };
    }
}
