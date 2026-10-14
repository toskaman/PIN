// Export resolved call edges and defined strings with their code references.
// @category PIN.Research
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.*;
import ghidra.program.model.symbol.*;
import java.nio.file.*;
import java.nio.charset.StandardCharsets;
import java.io.BufferedWriter;

public class ExportClientReferences extends GhidraScript {
    @Override public void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length != 1) throw new IllegalArgumentException("new output directory required");
        Path output = Paths.get(args[0]);
        Files.createDirectory(output);
        int functions = 0, calls = 0, strings = 0, references = 0;
        try (BufferedWriter callWriter = Files.newBufferedWriter(output.resolve("calls.jsonl"), StandardCharsets.UTF_8);
             BufferedWriter stringWriter = Files.newBufferedWriter(output.resolve("strings.jsonl"), StandardCharsets.UTF_8)) {
            FunctionIterator iterator = currentProgram.getFunctionManager().getFunctions(true);
            while (iterator.hasNext()) {
                monitor.checkCancelled();
                Function function = iterator.next();
                for (Function target : function.getCalledFunctions(monitor)) {
                    callWriter.write("{\"from\":"+ExportClientKnowledge.q(function.getEntryPoint().toString())+
                        ",\"from_name\":"+ExportClientKnowledge.q(function.getName())+
                        ",\"to\":"+ExportClientKnowledge.q(target.getEntryPoint().toString())+
                        ",\"to_name\":"+ExportClientKnowledge.q(target.getName())+"}\n");
                    calls++;
                }
                functions++;
                if (functions % 10000 == 0) println("PIN_CALLS "+functions);
            }
            DataIterator data = currentProgram.getListing().getDefinedData(true);
            while (data.hasNext()) {
                monitor.checkCancelled();
                Data item = data.next();
                Object value = item.getValue();
                if (!(value instanceof String)) continue;
                StringBuilder refs = new StringBuilder("[");
                boolean first = true;
                ReferenceIterator incoming = currentProgram.getReferenceManager().getReferencesTo(item.getMinAddress());
                while (incoming.hasNext()) {
                    Reference ref = incoming.next();
                    Function source = currentProgram.getFunctionManager().getFunctionContaining(ref.getFromAddress());
                    if (!first) refs.append(",");
                    refs.append("{\"address\":").append(ExportClientKnowledge.q(ref.getFromAddress().toString()))
                        .append(",\"function\":").append(source == null ? "null" : ExportClientKnowledge.q(source.getEntryPoint().toString()))
                        .append(",\"function_name\":").append(source == null ? "null" : ExportClientKnowledge.q(source.getName()))
                        .append(",\"reference_type\":").append(ExportClientKnowledge.q(ref.getReferenceType().toString())).append("}");
                    first = false;
                    references++;
                }
                stringWriter.write("{\"address\":"+ExportClientKnowledge.q(item.getMinAddress().toString())+
                    ",\"text\":"+ExportClientKnowledge.q(value.toString())+",\"references\":"+refs.append("]")+"}\n");
                strings++;
            }
        }
        Files.writeString(output.resolve("summary.json"),
            "{\"program\":"+ExportClientKnowledge.q(currentProgram.getName())+
            ",\"sha256\":"+ExportClientKnowledge.q(currentProgram.getExecutableSHA256())+
            ",\"functions\":"+functions+",\"resolved_call_edges\":"+calls+",\"defined_strings\":"+strings+
            ",\"string_references\":"+references+",\"indirect_calls_may_be_unresolved\":true}",
            StandardCharsets.UTF_8, StandardOpenOption.CREATE_NEW);
    }
}
