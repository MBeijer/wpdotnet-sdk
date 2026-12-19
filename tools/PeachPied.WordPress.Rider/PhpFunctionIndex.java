package net.peachpied.rider;

import java.io.BufferedReader;
import java.io.IOException;
import java.nio.file.Path;
import java.util.*;

final class PhpFunctionIndex {
    record Target(Path file, int offset, String symbol) {
        String name() {
            int prefix = Math.max(symbol.lastIndexOf(':'), symbol.lastIndexOf('\\'));
            return symbol.substring(prefix < 0 && symbol.startsWith("#") ? 1 : prefix + 1);
        }
    }

    private final Map<Path, Map<Integer, String>> calls = new HashMap<>();
    private final Map<String, List<Target>> declarations = new HashMap<>();
    private final Map<String, List<Target>> parents = new HashMap<>();
    private final Map<Path, String> projects = new HashMap<>();
    private final Map<String, Set<String>> dependencies = new HashMap<>();

    PhpFunctionIndex(BufferedReader reader) throws IOException {
        String project = null;
        Path file = null;
        Map<Integer, String> sites = null;
        // Reuse qualified names across the many callers of common functions.
        var symbols = new HashMap<String, String>();
        for (String line; (line = reader.readLine()) != null;) {
            var fields = line.split("\\t", 3);
            switch (fields[0]) {
                case "P" -> {
                    project = fields[1];
                    dependencies.put(project, new HashSet<>(Arrays.asList(fields[2].split("\\t"))));
                }
                case "F" -> {
                    file = Path.of(fields[1]);
                    sites = new HashMap<>();
                    calls.put(file, sites);
                    projects.put(file, project);
                }
                case "B" -> parents.computeIfAbsent(key(fields[1]), k -> new ArrayList<>())
                    .add(new Target(file, 0, key(fields[2])));
                case "D" -> {
                    String symbol = fields[2];
                    var target = new Target(file, Integer.parseInt(fields[1]), symbol);
                    declarations.computeIfAbsent(key(symbol), k -> new ArrayList<>()).add(target);
                    int separator = symbol.indexOf("::");
                    if (separator > 0) {
                        // Only dynamic receivers use the unqualified method bucket.
                        declarations.computeIfAbsent(key(symbol.substring(separator)), k -> new ArrayList<>()).add(target);
                    }
                }
                case "C" -> {
                    String symbol = symbols.computeIfAbsent(fields[2], PhpFunctionIndex::key);
                    sites.put(Integer.parseInt(fields[1]), symbol);
                }
                default -> throw new IOException("Unexpected PHP index record");
            }
        }
    }

    private static String key(String name) { return name.toLowerCase(Locale.ROOT); }

    int fileCount() { return calls.size(); }

    List<Target> find(Path file, CharSequence text, int offset) {
        var sites = calls.get(file);
        if (sites == null || offset < 0 || offset > text.length()) return List.of();
        while (offset > 0 && Character.isUnicodeIdentifierPart(text.charAt(offset - 1))) offset--;
        String call = sites.get(offset);
        // A type reference starts at the beginning of its namespace prefix.
        while (call == null && offset > 0 && text.charAt(offset - 1) == '\\') {
            offset--;
            while (offset > 0 && Character.isUnicodeIdentifierPart(text.charAt(offset - 1))) offset--;
            call = sites.get(offset);
        }
        if (call == null) return List.of();
        var visible = dependencies.get(projects.get(file));

        int split = call.indexOf('\t');
        if (split >= 0) {
            // PHP tries the current namespace before the global fallback.
            var result = lookup(visible, call.substring(0, split));
            return result.isEmpty() ? lookup(visible, call.substring(split + 1)) : result;
        }

        int separator = call.indexOf("::");
        if (separator > 0) {
            String method = call.substring(separator);
            return method(visible, call.substring(0, separator), method, new HashSet<>());
        }
        return lookup(visible, call);
    }

    private List<Target> lookup(Set<String> visible, String symbol) {
        return declarations.getOrDefault(symbol, List.of()).stream()
            .filter(t -> visible.contains(projects.get(t.file()))).toList();
    }

    private List<Target> method(Set<String> visible, String owner, String method, Set<String> seen) {
        if (!seen.add(owner)) return List.of();
        var direct = lookup(visible, owner + method);
        if (!direct.isEmpty()) return direct;
        for (var base : parents.getOrDefault(owner, List.of())) {
            if (!visible.contains(projects.get(base.file()))) continue;
            var inherited = method(visible, base.symbol(), method, seen);
            if (!inherited.isEmpty()) return inherited;
        }
        return List.of();
    }
}
