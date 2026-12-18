#pragma warning disable CA1812 // Instantiated by System.Text.Json.
namespace JumpStart.Providers.FanartTv;

// Wire type for one image of https://webservice.fanart.tv/v3/. Every value, the likes included, is a string.
internal sealed class FanartTvImage
{
    public string? Id { get; set; }

    public string? Url { get; set; }

    public string? Lang { get; set; }

    public string? Likes { get; set; }
}
