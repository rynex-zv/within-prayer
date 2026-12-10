# World Magnetic Model coefficients

`WMM.COF` is NOAA's official coefficient file, embedded unchanged in WithinPrayer.Core.
It is read at runtime by `WorldMagneticModel` to convert magnetic compass headings to true north
the same way on Web, Android, Windows and iOS. Nothing is downloaded at runtime.

Current model: **WMM-2025** (epoch 2025.0, valid 2025.0–2030.0), header `2025.0 WMM-2025 11/13/2024`.
Source: https://www.ncei.noaa.gov/products/world-magnetic-model/wmm-coefficients

## Replacing the model (e.g. WMM2030)

1. Replace `WMM.COF` here with the new NOAA file (keep the file name).
2. Replace the NOAA test-value files in `WithinPrayer.Tests/Location/TestData/` with the new release's
   `WMMxxxx_TestValues.txt` / `WMMxxxx_TEST_VALUES.txt`, and update the file names in
   `WorldMagneticModelTests` if NOAA renames them.
3. Run the tests. No code change is needed: epoch, name, degree and validity window come from the file.
