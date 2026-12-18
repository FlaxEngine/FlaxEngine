// Copyright (c) Wojciech Figat. All rights reserved.

namespace FlaxEditor.Utilities
{
    /// <summary>
    /// Editor constants and global properties.
    /// </summary>
    internal class Constants
    {
        public const string DiscordUrl = "https://flaxengine.com/discord";
        public const string DocsUrl = "https://docs.flaxengine.com/";
        public const string BugTrackerUrl = "https://github.com/FlaxEngine/FlaxEngine/issues";
        public const string WebsiteUrl = "https://flaxengine.com";
        public const string FacebookUrl = "https://facebook.com/FlaxEngine";
        public const string YoutubeUrl = "https://youtube.com/c/FlaxEngine";
        public const string TwitterUrl = "https://twitter.com/FlaxEngine";

#if PLATFORM_MAC
        public const string ShowInExplorer = "Show in Finder";
#else
        public const string ShowInExplorer = "Show in explorer";
#endif

        public const float UIMargin = 4.0f;
        public const float UIAccent = 4.0f;
        public const uint ColorModifiedValue = 0xA9A906;
        public const uint ColorModifiedValuePrefab = 0x007ACC;
        public const uint ColorPrefab = 0x3ECB4C;
        public const uint ColorNavigation = 0xCEF43A;
        public const uint ColorAudio = 0xF87C36;
        public const uint ColorLighting = 0xFFD233;
        public const uint ColorPhysics = 0x3CE3A7;
        public const uint ColorUI = 0x00A1FC;
        public const uint ColorCode = 0x007CC1;
        public const uint ColorPurpleFX = 0x9C1C9C;
        public const uint ColorRed = 0xFF4E36;
        public const uint ColorBlueGray = 0x3B6F9E;
        public const uint ColorBlueGrayLight = 0xD9D9D9;
    }
}
