// Restrict the single analysis that exhausts heap on this Flash DLL; record the limitation.
// @category PIN.Research
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.Program;
import java.nio.file.*;
import java.nio.charset.StandardCharsets;

public class AvoidPathologicalConstPropagation extends GhidraScript {
    @Override public void run() throws Exception {
        String[] args=getScriptArgs();
        if (args.length!=1) throw new IllegalArgumentException("new policy output JSON required");
        var options=currentProgram.getOptions(Program.ANALYSIS_PROPERTIES);
        String option=null;
        for (String name:options.getOptionNames()) {
            if (name.endsWith("Constant Reference Analyzer")) {
                if (option!=null) throw new IllegalStateException("ambiguous analyzer name");
                option=name;
            }
        }
        if (option==null) throw new IllegalStateException("no constant reference analyzer found");
        setAnalysisOption(currentProgram,option,"false");
        if (options.getBoolean(option,true)) throw new IllegalStateException("analyzer still enabled");
        Files.writeString(Paths.get(args[0]),"{\"program\":"+ExportClientKnowledge.q(currentProgram.getName())+
            ",\"sha256\":"+ExportClientKnowledge.q(currentProgram.getExecutableSHA256())+
            ",\"disabled_analyzer\":"+ExportClientKnowledge.q(option)+
            ",\"reason\":\"Constant propagation exhausted heap at both 2G and 8G\",\"constant_reference_analysis_complete\":false}",
            StandardCharsets.UTF_8,StandardOpenOption.CREATE_NEW);
        println("PIN_DISABLED_ANALYZER "+option);
    }
}
