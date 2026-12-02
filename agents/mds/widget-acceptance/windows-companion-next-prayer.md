# Windows 10/11 Companion — Next prayer

##input

Widget profile template: Next prayer. Target: Windows 10/11 Companion.

##Actions

Build, install without clearing existing data, add the real widget, bind a profile, resize through every supported family, change language/theme/location, restart, and exercise every available action.

##Tested

277/277 Core tests passed. Both isolated widget-development and normal Windows builds passed with zero errors and warnings. A real Windows 11 run opened the second in-process Companion window and rendered Next prayer data from Core (Fajr 04:32, following Sunrise 06:45, target-based countdown). The Widgets settings page exposed a populated React UI Automation tree and all Companion controls. Logged local widget queries completed in 0–1 ms backend time and 5–125 ms frontend round trip.

##Faild+why

BLOCKED: Windows 10, DPI 100/150/200%, multi-monitor, startup registry round-trip, drag, and HTML-close interaction acceptance are not complete. Windows screen capture/input was denied by the test helper, so no screenshot or click pass is claimed.

##things to fix

Complete the remaining host matrix and interaction evidence, including saved position, semantic resize, startup-only launch, HTML close, DPI and multi-monitor screenshots.

##remarks

The real window launch, Core projection, settings accessibility, build and timing checks pass. Overall status remains قيد التنفيذ until every blocked host interaction passes.

