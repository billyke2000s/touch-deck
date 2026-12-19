using TouchDeck.Core;

namespace TouchDeck.UI.Widgets
{
    public static class TileFactory
    {
        public static TileView Create(ButtonConfig? b, int row, int col) => b?.Widget switch
        {
            null => new EmptyTileView(row, col),
            WidgetType.Key => new KeyView(row, col),
            WidgetType.NowPlaying => new NowPlayingWidget(row, col),
            WidgetType.Clock => new ClockWidget(row, col),
            WidgetType.Sensors => new SensorsWidget(row, col),
            WidgetType.Graph => new GraphWidget(row, col),
            WidgetType.Mixer => new MixerWidget(row, col),
            WidgetType.Visualizer => new VisualizerWidget(row, col),
            WidgetType.ObsPreview => new ObsPreviewWidget(row, col),
            WidgetType.WebPanel => new WebPanelWidget(row, col),
            WidgetType.Webcam => new WebcamWidget(row, col),
            WidgetType.Weather => new WeatherWidget(row, col),
            WidgetType.Timer => new TimerWidget(row, col),
            WidgetType.Photos => new PhotosWidget(row, col),
            WidgetType.Twitch => new TwitchWidget(row, col),
            WidgetType.Minecraft => new MinecraftWidget(row, col),
            WidgetType.Proxmox => new ProxmoxWidget(row, col),
            WidgetType.Scenes => new ScenesWidget(row, col),
            WidgetType.MicMeter => new MicMeterWidget(row, col),
            WidgetType.StreamHealth => new StreamHealthWidget(row, col),
            WidgetType.About => new AboutWidget(row, col),
            WidgetType.Chat => new ChatWidget(row, col),
            _ => new KeyView(row, col),
        };
    }
}
