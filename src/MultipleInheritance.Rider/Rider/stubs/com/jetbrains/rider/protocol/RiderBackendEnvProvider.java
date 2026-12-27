package com.jetbrains.rider.protocol;

/** Compile-time stand-in for Rider's extension point, so that the plugin builds without Rider's jars. Not shipped. */
public interface RiderBackendEnvProvider {
    Iterable<kotlin.Pair<String, String>> getEnvironment();
}
