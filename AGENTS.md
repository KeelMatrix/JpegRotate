# Repository development

The library lives in `src/KeelMatrix.JpegRotate/`. Behavioral tests live in `tests/`. Run a focused test with `dotnet test --filter FullyQualifiedName~TestName` from the root.

Keep validation and coefficient transformation separate. The complete bounded preflight must succeed before allocating coefficient grids. Preserve the single managed runtime dependency and keep its types out of the public API. Use generated or provenance-cleared test images.

Update the API baseline and XML documentation for public API edits. Keep the README, changelog, security policy, sample and tests aligned with user-visible changes. Pack the package README beside the shipping project.

Run ./build/Validate.ps1 before handing off package or workflow changes. See docs/Development.md for the native oracle and resource workloads.
