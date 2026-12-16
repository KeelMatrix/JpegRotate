# Security policy

Report vulnerabilities privately through [GitHub Security Advisories](https://github.com/KeelMatrix/JpegRotate/security/advisories/new). Include the affected version and a minimized synthetic reproduction. Keep confidential images and metadata out of reports.

The first public version is in development. The library reads untrusted input within the configured admission limits and treats codec warnings as errors. It suppresses raw codec diagnostics and never includes image or metadata bytes in failure messages. It performs no file, network, process or telemetry operations.

The memory estimate is scoped to each call. Hosts control aggregate concurrency and can isolate calls in a process with external time and memory limits. Cancellation may wait for a codec phase to return. ICC profile bytes are preserved after validating their JPEG chunk packaging. Treat the profile as untrusted data and evaluate it separately for privacy and intended use.
