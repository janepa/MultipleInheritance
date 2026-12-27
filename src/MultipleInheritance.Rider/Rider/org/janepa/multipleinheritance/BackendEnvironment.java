package org.janepa.multipleinheritance;

import com.jetbrains.rider.protocol.RiderBackendEnvProvider;
import java.io.IOException;
import java.io.InputStream;
import java.io.UncheckedIOException;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import kotlin.Pair;

/**
 * Has .NET compile the two engine assemblies the plugin patches, JetBrains.ReSharper.Psi.CSharp and
 * JetBrains.ReSharper.Feature.Services, when Rider starts, instead of using the machine code they ship with: on Windows,
 * Rider maps that code in a way that can't be patched.
 *
 * <p>The same goes for all assemblies that reference one of the two, directly or not. Without its machine code, .NET places
 * the fields of some classes of an assembly differently, and the machine code of the others would still look for them in
 * the old place. AssembliesToCompile.txt has the complete list. A test compares it with the installed Rider.
 */
public final class BackendEnvironment implements RiderBackendEnvProvider {
    private static final String VARIABLE = "DOTNET_ReadyToRunExcludeList";

    @Override
    public Iterable<Pair<String, String>> getEnvironment() {
        List<Pair<String, String>> environment = new ArrayList<>();
        if (System.getProperty("os.name", "").startsWith("Windows")) {
            String existing = System.getenv(VARIABLE);
            String assemblies = readAssemblies();
            environment.add(new Pair<>(VARIABLE, existing == null || existing.isBlank() ? assemblies : existing + ";" + assemblies));
        }

        return environment;
    }

    private static String readAssemblies() {
        try (InputStream list = BackendEnvironment.class.getResourceAsStream("AssembliesToCompile.txt")) {
            return String.join(";", new String(list.readAllBytes(), StandardCharsets.UTF_8).trim().split("\\s+"));
        } catch (IOException e) {
            throw new UncheckedIOException(e);
        }
    }
}
