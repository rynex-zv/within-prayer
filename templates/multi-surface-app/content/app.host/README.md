# app.host

Native host role for phone and Windows.

Use this folder for MAUI shell code, native permissions, notifications, alerts, native storage, calls, email, and hosted web assets.

Keep business logic in `core`.

With `widgetSupport=cross-platform`, implement `IWidgetRenderer<TOutput>` once per native host. Renderers receive only a resolved `WidgetRenderTree` plus `WidgetHostCapabilities`; they must not calculate domain data or choose content. Use `IWidgetHostNotifier` to refresh installed instances after an atomic profile/projection commit.

Run `WidgetProfileMigration.Normalize` before exposing stored profiles. Persist the returned document atomically, then retain the platform instance identifier through `WidgetInstanceAssignment`.
