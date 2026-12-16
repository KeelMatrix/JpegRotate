# Changelog

All notable changes are documented here. Versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- Rotate MCU-aligned, supported baseline and progressive YCbCr JPEGs by 90°, 180° or 270° using quantized DCT coefficients.
- Emit baseline JPEG with the rotated dimensions, sampling and JFIF density. Preserve admitted ICC chunks and discard recognized descriptive and orientation metadata.
- Validate scan order, Huffman tables, entropy padding and restart boundaries before rotating.
- Provide per-call limits, cooperative cancellation and typed errors for input, profile and resource failures.
- Target .NET 10 using a single managed codec dependency.
