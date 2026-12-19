package net.peachpied.rider;

import java.io.BufferedReader;
import java.io.StringReader;
import java.nio.file.Path;
import java.util.List;

// Exercise the index protocol without creating PHP fixtures or starting Rider.
public final class PhpFunctionIndexTest {
    public static void main(String[] args) throws Exception {
        var index = new PhpFunctionIndex(new BufferedReader(new StringReader("""
            P\tconsumer\tconsumer\tlibrary
            F\tcaller
            C\t0\t#Lib\\Reader
            C\t13\tLib\\Reader::OPEN
            C\t20\tLocal\\fetch\tfetch
            C\t30\tLocal\\update\tupdate
            C\t40\tLib\\Reader::read
            C\t50\tLib\\Reader::missing
            C\t60\t::open
            D\t70\tLocal\\update
            P\tlibrary\tlibrary
            F\tsource
            D\t1\t#Lib\\Reader
            B\tLib\\Reader\tLib\\Base
            D\t2\tLib\\Reader::open
            D\t3\tLib\\Base::read
            D\t4\tfetch
            D\t5\tupdate
            D\t6\tLib\\Writer::open
            D\t7\tLib\\Writer::missing
            P\tunrelated\tunrelated
            F\tother
            D\t8\tLib\\Reader::open
            D\t9\tLocal\\fetch
            """)));
        check(index, 6, 1);
        check(index, 14, 2);
        check(index, 20, 4);
        check(index, 30, 70);
        check(index, 40, 3);
        check(index, 50);
        check(index, 60, 2, 6);
    }

    private static void check(PhpFunctionIndex index, int caret, Integer... expected) {
        var text = "\\Lib\\Reader::open" + " ".repeat(60);
        var actual = index.find(Path.of("caller"), text, caret).stream().map(PhpFunctionIndex.Target::offset).toList();
        if (!actual.equals(List.of(expected))) throw new AssertionError("Caret " + caret + " resolved to " + actual);
    }
}
