# Windows 10/11 Companion — Tasbih

##input

Widget profile template: Tasbih. Target: Windows 10/11 Companion.

##Actions

Build, install without clearing existing data, add the real widget, bind a profile, resize through every supported family, change language/theme/location, restart, and exercise every available action.

##Tested

277/277 Core tests and both Windows build modes passed. The real Windows 11 Companion host opened in-process and the shared settings/editor UI exposed the Tasbih template and semantic dimensions through a populated UI Automation tree.

##Faild+why

BLOCKED: the real Tasbih render and +1 action, Windows 10, DPI, multi-monitor, drag, HTML close and startup matrix is not complete.

##things to fix

Run the Tasbih profile in the native Companion and complete +1, persistence, timing, accessibility and screenshot evidence.

##remarks

Status remains قيد التنفيذ; no template-specific pass is inferred from the successful Next prayer host run.

