using System.Net;

namespace Rpg.Web;

/// <summary>Tells the session service when the server answers 401 (session ended): the layout then shows the sign-in page.</summary>
public sealed class UnauthorizedHandler : DelegatingHandler
{
    public UnauthorizedHandler() : base(new HttpClientHandler())
    {
    }

    public Action? OnUnauthorized { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            OnUnauthorized?.Invoke();
        return response;
    }
}
