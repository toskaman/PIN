// Retry explicit failed functions without changing the analyzed program or previous evidence.
// @category PIN.Research
import ghidra.app.script.GhidraScript;
import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileResults;
import ghidra.app.decompiler.DecompileOptions;
import ghidra.program.model.listing.Function;
import java.nio.file.*;
import java.nio.charset.StandardCharsets;
import java.io.BufferedWriter;

public class RetryClientFunctions extends GhidraScript {
    @Override public void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length < 3 || args.length > 4) throw new IllegalArgumentException("new output dir, address file, timeout seconds, optional predicate-off");
        Path output = Paths.get(args[0]);
        Files.createDirectory(output);
        int timeout = Integer.parseInt(args[2]);
        int total = 0, failed = 0;
        DecompInterface decompiler = new DecompInterface();
        boolean predicateOff = args.length == 4 && args[3].equals("predicate-off");
        if (args.length == 4 && !predicateOff) throw new IllegalArgumentException("unknown option");
        if (predicateOff) {
            DecompileOptions options = new DecompileOptions();
            options.setPredicate(false);
            decompiler.setOptions(options);
        }
        try (BufferedWriter writer = Files.newBufferedWriter(output.resolve("retry-functions.jsonl"),
                StandardCharsets.UTF_8, StandardOpenOption.CREATE_NEW)) {
            if (!decompiler.openProgram(currentProgram)) throw new IllegalStateException("cannot open program");
            for (String line : Files.readAllLines(Paths.get(args[1]))) {
                if (line.isBlank()) continue;
                Function function = currentProgram.getFunctionManager().getFunctionAt(toAddr(line.trim()));
                if (function == null) throw new IllegalArgumentException("not a discovered function: "+line);
                DecompileResults result = decompiler.decompileFunction(function, timeout, monitor);
                boolean ok = result != null && result.decompileCompleted() && result.getDecompiledFunction() != null;
                writer.write("{\"address\":"+ExportClientKnowledge.q(function.getEntryPoint().toString())+
                    ",\"name\":"+ExportClientKnowledge.q(function.getName())+
                    ",\"status\":"+ExportClientKnowledge.q(ok ? "DECOMPILED" : "FAILED")+
                    ",\"error\":"+ExportClientKnowledge.q(result == null ? "null result" : result.getErrorMessage())+
                    ",\"pseudocode\":"+ExportClientKnowledge.q(ok ? result.getDecompiledFunction().getC() : "")+"}\n");
                total++;
                if (!ok) failed++;
                writer.flush();
                println("PIN_RETRY "+function.getEntryPoint()+" "+(ok ? "DECOMPILED" : "FAILED"));
            }
        } finally { decompiler.dispose(); }
        Files.writeString(output.resolve("summary.json"),
            "{\"program\":"+ExportClientKnowledge.q(currentProgram.getName())+
            ",\"sha256\":"+ExportClientKnowledge.q(currentProgram.getExecutableSHA256())+
            ",\"attempted\":"+total+",\"failed\":"+failed+",\"timeout_seconds\":"+timeout+
            ",\"predicate_simplification_disabled\":"+predicateOff+"}",
            StandardCharsets.UTF_8, StandardOpenOption.CREATE_NEW);
    }
}
