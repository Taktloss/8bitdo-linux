"""Headless Ghidra export: decompile all exports of 8BitDoAdvance.dll plus callees (depth-limited).

Usage: python3 -I ghidra_export.py <dll> <outdir> [projectdir]
"""
import os
import sys

import pyghidra

dll, outdir = sys.argv[1], sys.argv[2]
projdir = sys.argv[3] if len(sys.argv) > 3 else os.path.join(outdir, "_ghidra_project")
os.makedirs(outdir, exist_ok=True)
os.makedirs(projdir, exist_ok=True)
MAX_DEPTH = 3

pyghidra.start()
from ghidra.app.decompiler import DecompInterface  # noqa: E402
from ghidra.util.task import ConsoleTaskMonitor  # noqa: E402

with pyghidra.open_program(dll, project_location=projdir, project_name="advance", analyze=True) as flat:
    prog = flat.getCurrentProgram()
    fm = prog.getFunctionManager()
    st = prog.getSymbolTable()
    mon = ConsoleTaskMonitor()
    dec = DecompInterface()
    dec.openProgram(prog)

    def resolve(f):
        # follow incremental-link jmp thunks
        seen = 0
        while f is not None and seen < 5:
            if f.isThunk():
                f = f.getThunkedFunction(True)
            else:
                body = f.getBody()
                if body.getNumAddresses() <= 5:
                    ins = prog.getListing().getInstructionAt(f.getEntryPoint())
                    if ins and ins.getMnemonicString().upper() == "JMP":
                        flows = ins.getFlows()
                        if flows:
                            t = fm.getFunctionAt(flows[0]) or flat.createFunction(flows[0], None)
                            f = t
                            seen += 1
                            continue
                break
            seen += 1
        return f

    exports = []
    for sym in st.getAllSymbols(True):
        if sym.isExternalEntryPoint():
            f = fm.getFunctionAt(sym.getAddress()) or flat.createFunction(sym.getAddress(), None)
            if f is not None:
                exports.append((sym.getName(), resolve(f)))

    done = {}
    index = []

    def dump(f, label, depth):
        if f is None:
            return
        key = f.getEntryPoint().getOffset()
        if key in done:
            return
        name = f.getName()
        done[key] = name
        res = dec.decompileFunction(f, 120, mon)
        code = res.getDecompiledFunction().getC() if res and res.decompileCompleted() else "// decompile failed\n"
        sub = "exports" if depth == 0 else "callees"
        os.makedirs(os.path.join(outdir, sub), exist_ok=True)
        fname = f"{label or name}_{key:08x}.c".replace("@", "_").replace("?", "_")
        with open(os.path.join(outdir, sub, fname), "w") as fh:
            fh.write(f"// {name} @ {key:#x} (from {label})\n{code}")
        index.append(f"{depth}\t{key:#x}\t{label}\t{name}")
        if depth < MAX_DEPTH:
            for c in f.getCalledFunctions(mon):
                c = resolve(c)
                if c is None or c.isExternal():
                    continue
                dump(c, None, depth + 1)

    for label, f in sorted(exports, key=lambda x: x[0]):
        dump(f, label, 0)

    with open(os.path.join(outdir, "index.tsv"), "w") as fh:
        fh.write("\n".join(index))
    print("exports", len(exports), "functions", len(done))
