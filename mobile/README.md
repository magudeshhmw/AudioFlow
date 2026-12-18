# AudioFlow Mobile

Android side of AudioFlow. For now it contains only `:protocol`, the pure-Kotlin protocol model
(`protocol/PROTOCOL.md`). The Android app module (`:app`, Kotlin + Jetpack Compose) arrives in Phase 4.

## Test
Needs JDK 17. The Gradle 9.1.0 wrapper is included.

```
cd mobile
gradlew :protocol:test
```

The tests read the shared fixtures in `../protocol/fixtures`, the same files the C# tests use
(`tests/AudioFlow.Tests/ProtocolTests.cs`). Both sides must produce byte-identical canonical output.

To check a message produced elsewhere (for example `afpoc inventory --json > msg.json` on Windows), set
`AUDIOFLOW_EXTRA_MESSAGE=<path>` before running the tests.
