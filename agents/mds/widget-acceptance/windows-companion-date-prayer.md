# Windows 10/11 Companion — Date and prayer

##input

Widget profile template: Date and prayer. Target: Windows 10/11 Companion.

##Actions

Build, install without clearing existing data, add the real widget, bind a profile, resize through every supported family, change language/theme/location, restart, and exercise every available action.

##Tested

277/277 Core tests and both Windows build modes passed. The real Windows 11 Companion host opened in-process and the shared settings/editor UI exposed the Date and prayer template and semantic dimensions through a populated UI Automation tree.

##Faild+why

BLOCKED: the real Date and prayer render, Windows 10, DPI, multi-monitor, drag, HTML close and startup matrix is not complete.

##things to fix

Run the Date and prayer profile in the native Companion and complete interaction, persistence, timing, accessibility and screenshot evidence.

##remarks

Status remains قيد التنفيذ; no template-specific pass is inferred from the successful Next prayer host run.

