#if ANDROID
using Android.Content;
using Android.Hardware;
using Android.Runtime;
using MauiWebber;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// Qibla orientation on Android from the fused rotation-vector sensor, published as a device→earth quaternion.
/// MAUI's Compass reports getOrientation()'s azimuth of the device's top edge, which degenerates as the phone is
/// tilted toward upright (the top edge then points at the sky): tilting changed the heading as if the phone were
/// turned. The page derives the heading from the quaternion with the same tilt-compensated math the browser uses
/// (headingFromQuaternion: top edge when flat/tilted, rear camera when upright).
/// </summary>
internal sealed class AndroidOrientationSource : Java.Lang.Object, ISensorEventListener {
    private readonly SensorManager? _manager;
    private readonly Sensor? _sensor;
    private readonly string _reference;
    private bool _running;

    public AndroidOrientationSource() {
        _manager = global::Android.App.Application.Context.GetSystemService(Context.SensorService) as SensorManager;
        // ROTATION_VECTOR fuses gyroscope + accelerometer + magnetometer (smooth, magnetic north). Phones without a
        // gyroscope expose GEOMAGNETIC_ROTATION_VECTOR (accelerometer + magnetometer), still tilt-correct.
        _sensor = _manager?.GetDefaultSensor(SensorType.RotationVector) ?? _manager?.GetDefaultSensor(SensorType.GeomagneticRotationVector);
        _reference = "magnetic";
    }

    public bool IsSupported => _sensor is not null;

    public void Start() {
        if (_running || _manager is null || _sensor is null) return;
        _running = _manager.RegisterListener(this, _sensor, SensorDelay.Game);
    }

    public void Stop() {
        if (!_running) return;
        _manager?.UnregisterListener(this);
        _running = false;
    }

    public void OnAccuracyChanged(Sensor? sensor, [GeneratedEnum] SensorStatus accuracy) {
    }

    public void OnSensorChanged(SensorEvent? e) {
        var values = e?.Values;
        if (values is null || values.Count < 3) return;
        double x = values[0], y = values[1], z = values[2];
        // values[3] (cos θ/2) is optional before API 18; derive it from the unit-quaternion constraint.
        var w = values.Count > 3 ? values[3] : Math.Sqrt(Math.Max(0, 1 - x * x - y * y - z * z));
        // Top-edge heading for pages that predate the quaternion field (a remote web bundle may be older).
        var topHeading = Math.Atan2(2 * (x * y - w * z), 1 - 2 * (x * x + z * z)) * 180 / Math.PI;
        MauiWebberEventHub.PublishSensor(new {
            type = "qibla.heading",
            heading = (topHeading + 360) % 360,
            quaternion = new[] { x, y, z, w },
            reference = _reference,
            frame = "device",
            accuracy = (double?)null
        });
    }
}
#endif
