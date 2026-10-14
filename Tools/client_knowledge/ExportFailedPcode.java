// Preserve instruction-level p-code when higher-level C recovery fails.
// @category PIN.Research
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.*;
import java.nio.file.*;
import java.nio.charset.StandardCharsets;
import java.io.BufferedWriter;

public class ExportFailedPcode extends GhidraScript {
    @Override public void run() throws Exception {
        String[] args=getScriptArgs();
        if (args.length!=2) throw new IllegalArgumentException("new output directory, address file required");
        Path output=Paths.get(args[0]);Files.createDirectory(output);
        int functions=0,instructions=0,errors=0;
        try (BufferedWriter writer=Files.newBufferedWriter(output.resolve("pcode.jsonl"),StandardCharsets.UTF_8)) {
            for (String line:Files.readAllLines(Paths.get(args[1]))) {
                if (line.isBlank()) continue;
                Function function=currentProgram.getFunctionManager().getFunctionAt(toAddr(line.trim()));
                if (function==null) throw new IllegalArgumentException("Unknown function "+line);
                InstructionIterator iterator=currentProgram.getListing().getInstructions(function.getBody(),true);
                while (iterator.hasNext()) {
                    monitor.checkCancelled();
                    var instruction=iterator.next();
                    StringBuilder pcode=new StringBuilder();
                    String error="";
                    try {
                        for (var op:instruction.getPcode()) pcode.append(op.toString()).append("\n");
                    } catch (Exception exception) { error=exception.toString();errors++; }
                    writer.write("{\"function\":"+ExportClientKnowledge.q(function.getEntryPoint().toString())+
                        ",\"instruction\":"+ExportClientKnowledge.q(instruction.getAddress().toString())+
                        ",\"assembly\":"+ExportClientKnowledge.q(instruction.toString())+
                        ",\"pcode\":"+ExportClientKnowledge.q(pcode.toString())+
                        ",\"error\":"+ExportClientKnowledge.q(error)+"}\n");
                    instructions++;
                }
                functions++;
            }
        }
        Files.writeString(output.resolve("summary.json"),"{\"program\":"+ExportClientKnowledge.q(currentProgram.getName())+
            ",\"sha256\":"+ExportClientKnowledge.q(currentProgram.getExecutableSHA256())+
            ",\"functions\":"+functions+",\"instructions\":"+instructions+",\"instruction_errors\":"+errors+
            ",\"high_level_pseudocode_recovered\":false}",StandardCharsets.UTF_8,StandardOpenOption.CREATE_NEW);
    }
}
