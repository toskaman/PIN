// Export every discovered native function, with explicit failures and address provenance.
// @category PIN.Research
import ghidra.app.script.GhidraScript;
import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileResults;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.InstructionIterator;
import java.nio.file.*;
import java.nio.charset.StandardCharsets;
import java.io.BufferedWriter;
import java.util.*;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicInteger;

public class ExportClientKnowledge extends GhidraScript {
    static String q(String s) {
        if (s == null) return "null";
        StringBuilder b = new StringBuilder("\"");
        for (char c : s.toCharArray()) {
            if (c == '"' || c == '\\') b.append('\\').append(c);
            else if (c < 32) b.append(String.format("\\u%04x", (int)c));
            else b.append(c);
        }
        return b.append('"').toString();
    }
    @Override public void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length != 1) throw new IllegalArgumentException("output directory required");
        Path out = Paths.get(args[0]);
        Files.createDirectories(out);
        if (Files.exists(out.resolve("summary.json"))) throw new IllegalStateException("existing export");
        ArrayList<Function> functions = new ArrayList<>();
        currentProgram.getFunctionManager().getFunctions(true).forEachRemaining(functions::add);
        AtomicInteger next = new AtomicInteger(), done = new AtomicInteger(), failed = new AtomicInteger();
        int workers = 4;
        ExecutorService executor = Executors.newFixedThreadPool(workers);
        ArrayList<Future<?>> jobs = new ArrayList<>();
        for (int w = 0; w < workers; w++) {
            final int worker = w;
            jobs.add(executor.submit(() -> {
                DecompInterface decompiler = new DecompInterface();
                try (BufferedWriter writer = Files.newBufferedWriter(out.resolve("functions-"+worker+".jsonl"),
                        StandardCharsets.UTF_8, StandardOpenOption.CREATE_NEW)) {
                    if (!decompiler.openProgram(currentProgram)) throw new IllegalStateException("cannot open program");
                    int index;
                    while ((index = next.getAndIncrement()) < functions.size()) {
                        monitor.checkCancelled();
                        Function f = functions.get(index);
                        DecompileResults r = decompiler.decompileFunction(f, 30, monitor);
                        boolean ok = r != null && r.decompileCompleted() && r.getDecompiledFunction() != null;
                        String code = ok ? r.getDecompiledFunction().getC() : "";
                        String error = r == null ? "null decompiler result" : r.getErrorMessage();
                        StringBuilder asm = new StringBuilder();
                        InstructionIterator instructions = currentProgram.getListing().getInstructions(f.getBody(), true);
                        while (instructions.hasNext()) {
                            var instruction = instructions.next();
                            asm.append(instruction.getAddress()).append(" ").append(instruction).append("\n");
                        }
                        writer.write("{\"address\":"+q(f.getEntryPoint().toString())+",\"name\":"+q(f.getName())+
                            ",\"signature_inferred\":"+q(f.getPrototypeString(true,true))+
                            ",\"status\":"+q(ok?"DECOMPILED":"FAILED")+",\"error\":"+q(error)+
                            ",\"pseudocode\":"+q(code)+",\"assembly\":"+q(asm.toString())+"}\n");
                        if (!ok) failed.incrementAndGet();
                        int count = done.incrementAndGet();
                        if (count % 1000 == 0) {
                            writer.flush();
                            println("PIN_EXPORT "+count+"/"+functions.size()+" failed="+failed.get());
                        }
                    }
                } catch (Exception e) { throw new RuntimeException(e); }
                finally { decompiler.dispose(); }
            }));
        }
        executor.shutdown();
        for (Future<?> job : jobs) job.get();
        String summary = "{\"program\":"+q(currentProgram.getName())+",\"sha256\":"+
            q(currentProgram.getExecutableSHA256())+",\"functions_discovered\":"+functions.size()+
            ",\"functions_exported\":"+done.get()+",\"failed\":"+failed.get()+
            ",\"original_source_recovered\":false,\"undiscovered_functions_excluded\":true}";
        Files.writeString(out.resolve("summary.json"), summary, StandardCharsets.UTF_8, StandardOpenOption.CREATE_NEW);
        println("PIN_EXPORT_COMPLETE "+summary);
    }
}
