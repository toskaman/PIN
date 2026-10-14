// Recover one proven omitted reader loop in memory; invoke only with -readOnly -noanalysis.
// @category PIN.Research
import ghidra.app.script.GhidraScript;
import ghidra.app.cmd.disassemble.DisassembleCommand;
import ghidra.app.cmd.function.CreateFunctionCmd;
import ghidra.app.decompiler.*;
import ghidra.program.model.listing.*;
import ghidra.program.model.address.*;
import java.nio.file.*;
import java.nio.charset.StandardCharsets;

public class RecoverTextureIndexControlFlow extends GhidraScript {
    @Override public void run() throws Exception {
        String[] args=getScriptArgs();
        if(args.length!=1)throw new IllegalArgumentException("new evidence directory required");
        String expected="06b7038e96e9b0627502b3044f81093121ad8111e73e3e958773ca3e64ea890c";
        if(!expected.equalsIgnoreCase(currentProgram.getExecutableSHA256()))throw new IllegalStateException("Wrong exact engine hash");
        Path output=Paths.get(args[0]);Files.createDirectory(output);
        Function reader=getFunctionAt(toAddr("0129e560"));
        Function allocator=getFunctionAt(toAddr("016c9960"));
        if(reader==null || allocator==null)throw new IllegalStateException("Required discovered functions missing");
        boolean beforeNoReturn=allocator.hasNoReturn();
        boolean beforeLoop=reader.getBody().contains(toAddr("0129e909"));
        String beforeOverride=getInstructionAt(toAddr("0129e904")).getFlowOverride().toString();
        long beforeBody=reader.getBody().getNumAddresses();
        allocator.setNoReturn(false);
        int overrides=0,disassembled=0;
        for(int pass=0;pass<2;pass++) {
            AddressSet body=new AddressSet(reader.getBody());
            InstructionIterator instructions=currentProgram.getListing().getInstructions(body,true);
            while(instructions.hasNext()) {
                Instruction instruction=instructions.next();
                if(!instruction.getMnemonicString().equals("CALL"))continue;
                boolean target=false;
                for(Address flow:instruction.getFlows())if(flow.equals(allocator.getEntryPoint()))target=true;
                if(!target)continue;
                if(instruction.getFlowOverride()!=FlowOverride.NONE){instruction.setFlowOverride(FlowOverride.NONE);overrides++;}
                Address next=instruction.getAddress().add(instruction.getLength());
                DisassembleCommand command=new DisassembleCommand(next,null,true);
                if(!command.applyTo(currentProgram,monitor))throw new IllegalStateException("Fallthrough disassembly failed at "+next);
                disassembled++;
            }
            boolean changed=CreateFunctionCmd.fixupFunctionBody(currentProgram,reader,monitor);
            println("BODY_FIXUP_PASS "+pass+" changed="+changed);
        }
        boolean afterLoop=reader.getBody().contains(toAddr("0129e909"));
        if(!afterLoop)throw new IllegalStateException("Proven raw loop still absent from reader body");
        DecompInterface decompiler=new DecompInterface();
        DecompileOptions options=new DecompileOptions();options.setPredicate(false);decompiler.setOptions(options);
        String code,error,assembly="";boolean completed;
        try {
            if(!decompiler.openProgram(currentProgram))throw new IllegalStateException("Cannot open in-memory program");
            DecompileResults result=decompiler.decompileFunction(reader,60,monitor);
            completed=result!=null && result.decompileCompleted() && result.getDecompiledFunction()!=null;
            error=result==null ? "null result" : result.getErrorMessage();
            code=completed ? result.getDecompiledFunction().getC() : "";
        }finally{decompiler.dispose();}
        InstructionIterator instructions=currentProgram.getListing().getInstructions(reader.getBody(),true);
        while(instructions.hasNext()){Instruction instruction=instructions.next();assembly+=instruction.getAddress()+" "+instruction+"\n";}
        String report="{\"sha256\":"+ExportClientKnowledge.q(expected)+
            ",\"address\":\"0129e560\",\"callee\":\"016c9960\",\"callee_noreturn_before\":"+beforeNoReturn+
            ",\"callee_noreturn_after\":"+allocator.hasNoReturn()+",\"loop_in_body_before\":"+beforeLoop+
            ",\"loop_in_body_after\":"+afterLoop+",\"call_override_before\":"+ExportClientKnowledge.q(beforeOverride)+
            ",\"changed_call_overrides\":"+overrides+",\"fallthrough_disassembly_requests\":"+disassembled+
            ",\"body_bytes_before\":"+beforeBody+",\"body_bytes_after\":"+reader.getBody().getNumAddresses()+
            ",\"status\":"+ExportClientKnowledge.q(completed?"DECOMPILED":"FAILED")+
            ",\"error\":"+ExportClientKnowledge.q(error)+",\"pseudocode\":"+ExportClientKnowledge.q(code)+
            ",\"assembly\":"+ExportClientKnowledge.q(assembly)+",\"original_source_recovered\":false,"+
            "\"broader_callers_repaired\":false,\"intended_readonly_session\":true}";
        Files.writeString(output.resolve("reader.json"),report,StandardCharsets.UTF_8,StandardOpenOption.CREATE_NEW);
        println("TEXTURE_READER_CONTROLFLOW_RECOVERED "+completed+" "+beforeBody+" -> "+reader.getBody().getNumAddresses());
    }
}
