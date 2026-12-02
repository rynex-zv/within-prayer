# Calendar fixes — 2026-12-02

- [x] Review and commit existing native release, installers, packaging and test changes. Commit: `f580a19`; 27 architecture tests passed.
- [x] Correct Gregorian/Hijri year and month data, weekday offsets, headings, today and navigation using shared Core projections.
- [x] Align month headings and rows in RTL/LTR; make calendar text and controls readable with visible selection states. Year grid now has real container-query columns (2 phone, 3 tablet/desktop, 4 wide), narrow Intl weekday initials, Friday accent, today dot, localized range subheaders, RTL-aware chevrons and stronger active segments. Verified in browser at 1024 and 375 widths, Hijri + Gregorian.
- [ ] Adapt the desktop calendar to available width; improve bottom navigation without mobile overflow.
- [ ] Verify actual browser and rebuilt Windows behavior, desktop/mobile layouts and boundary dates; record results and commit each completed task.

Keep calendar display state in memory and use the same Umm al-Qura conversion as the prayer engine. Existing published native installers retain their release identity.

Shared calendar projection verification: 525 .NET tests passed, including Gregorian leap years, all twelve Hijri month boundaries and complete prayer rows spanning Gregorian months. TypeScript passed. Runtime/visual verification follows the layout task.
