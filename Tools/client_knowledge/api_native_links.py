"""Connect every embedded usage string to its exact image address and discovered code refs."""
import argparse
import json
from pathlib import Path


def build(run,output):
    run,output=Path(run),Path(output)
    if output.exists():raise FileExistsError('Preserve existing API link evidence')
    pe=json.loads((run/'corpus-expanded/pe/system/bin/FirefallClient.exe.pre_steam_patch.json').read_text())
    refs={}
    with (run/'references/FirefallClient-original/strings.jsonl').open(encoding='utf-8') as stream:
        for line in stream:
            row=json.loads(line);refs[int(row['address'],16)]=row
    linked=unresolved=0
    rows=[]
    with (run/'catalogs/embedded-api.jsonl').open(encoding='utf-8') as stream:
        for line in stream:
            row=json.loads(line);offset=int(row['file_offset'],16);address=None
            for section in pe['sections']:
                if section['raw_offset']<=offset<section['raw_offset']+section['raw_size']:
                    address=pe['image_base']+section['rva']+offset-section['raw_offset'];break
            native=refs.get(address)
            valid=native is not None and row['documentation'] in native['text']
            code_refs=[reference for reference in native['references'] if reference['function'] is not None] if valid else []
            row.update(image_address=f'{address:08x}' if address is not None else None,
                       defined_string_verified=valid,code_references=code_refs,
                       recovered_native_string=native['text'] if valid else None,
                       implementation_validated=False)
            linked+=bool(code_refs);unresolved+=not bool(code_refs);rows.append(row)
    report=dict(usage_strings=len(rows),with_code_references=linked,without_code_references=unresolved,
                original_source_recovered=False,rows=rows)
    output.write_text(json.dumps(report,indent=2),encoding='utf-8')
    return {key:report[key] for key in ('usage_strings','with_code_references','without_code_references')}


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('run');parser.add_argument('output')
    args=parser.parse_args();print(json.dumps(build(args.run,args.output),indent=2))
