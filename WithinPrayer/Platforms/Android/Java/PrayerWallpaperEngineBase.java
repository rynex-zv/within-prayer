package com.rynex.withinprayer;

import android.service.wallpaper.WallpaperService;

/**
 * WallpaperService.Engine is a Java inner class: a subclass must hand the service over as the enclosing instance
 * ("service.super()"). The .NET wrapper generator writes "super(service)" instead, which javac rejects, so the C#
 * engine (PrayerWallpaperService.PrayerEngine) derives from this class, which makes the right call.
 */
public class PrayerWallpaperEngineBase extends WallpaperService.Engine {
    public PrayerWallpaperEngineBase(WallpaperService service) {
        service.super();
    }
}
