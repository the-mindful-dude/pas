using FreneticUtilities.FreneticDataSyntax;
using SwarmUI.DataHolders;

namespace SwarmUI.Builtin_ComfyUIBackend;

public class ComfyUIAPIBackend : ComfyUIAPIAbstractBackend
{
    public class ComfyUIAPISettings : AutoConfiguration
    {
        /// <summary>Base web address of the ComfyUI instance.</summary>
        [SuggestionPlaceholder(Text = "ComfyUI's address...")]
        [ConfigComment("Base URL of an already-running ComfyUI instance, eg 'http://localhost:8188'. This connects over HTTP and does not install or launch Python, PyTorch, ComfyUI, or model files.")]
        public string Address = "";

        [ConfigComment("Whether the backend is allowed to revert to an 'idle' state if the API address is unresponsive.\nAn idle state is not considered an error, but cannot generate.\nIt will automatically return to 'running' if the API becomes available.")]
        public bool AllowIdle = false;

        [ConfigComment("How many extra requests may queue up on this backend while one is processing.")]
        public int OverQueue = 1;
    }

    public ComfyUIAPISettings Settings => SettingsRaw as ComfyUIAPISettings;

    /// <summary>Validates and normalizes a ComfyUI base URL without changing reverse-proxy path prefixes.</summary>
    /// <param name="address">The configured base URL.</param>
    /// <returns>An absolute HTTP(S) URL without a trailing slash.</returns>
    /// <exception cref="ArgumentException">The configured address is not a valid HTTP(S) base URL.</exception>
    public static string NormalizeAddress(string address)
    {
        string value = address?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException("ComfyUI address must be an absolute HTTP or HTTPS base URL without credentials, query parameters, or a fragment.", nameof(address));
        }
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    public override string WebAddress => NormalizeAddress(Settings.Address);

    public override bool CanIdle => Settings.AllowIdle;

    public override int OverQueue => Settings.OverQueue;

    public override Task Init()
    {
        return InitInternal(CanIdle);
    }
}
