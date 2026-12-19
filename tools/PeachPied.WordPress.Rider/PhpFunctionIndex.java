package net.peachpied.rider;

import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.regex.Pattern;

record PhpFunctionIndex(Path file, int line, int column) {
    private static final Pattern CALL = Pattern.compile(
        "(?<![\\w$\\\\>:])\\\\?([\\p{L}_][\\p{L}\\p{N}_]*(?:\\\\[\\p{L}_][\\p{L}\\p{N}_]*)*)\\s*\\(");

    static String callAt(String line, int column) {
        var matcher = CALL.matcher(line);
        while (matcher.find()) {
            if (column >= matcher.start() && column <= matcher.end(1))
                return matcher.group(1);
        }
        return null;
    }

    static List<PhpFunctionIndex> find(Path source, String name) throws IOException {
        var matches = new ArrayList<PhpFunctionIndex>();
        for (var dir = source.getParent(); dir != null && dir.getParent() != null; dir = dir.getParent()) {
            var obj = dir.resolve("obj");
            if (!Files.isDirectory(obj)) continue;
            try (var indexes = Files.find(obj, 4, (path, attrs) ->
                    path.endsWith("php-functions.tsv") && Files.isRegularFile(path.resolveSibling("modules.txt")))) {
                var index = indexes.max(java.util.Comparator.comparingLong(p -> p.toFile().lastModified()));
                if (index.isEmpty()) continue;
                try (var reader = Files.newBufferedReader(index.get())) {
                    for (String row; (row = reader.readLine()) != null;) {
                        if (row.indexOf('\t') != name.length() || !row.regionMatches(true, 0, name, 0, name.length()))
                            continue;
                        var fields = row.split("\\t", 4);
                        if (fields.length != 4) continue;
                        var target = dir.getParent().resolve(fields[3]).normalize();
                        if (target.startsWith(dir.getParent()) && target.toString().endsWith(".php"))
                            matches.add(new PhpFunctionIndex(target, Integer.parseInt(fields[1]), Integer.parseInt(fields[2])));
                    }
                }
                break;
            }
        }
        return matches;
    }
}
