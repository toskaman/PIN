"""PIN TestDrive orchestrator: drives the real FirefallClient.exe in tandem with the PIN GameServer.

    python -m Tools.testdrive status                 # hub, agents, players
    python -m Tools.testdrive run --launch           # start servers + client, run scenarios, stop
    python -m Tools.testdrive run                    # attach to a running stack (hub discovery file)
    python -m Tools.testdrive coverage <run dir>...  # coverage report from one or more runs

Development/test only. See Docs/TESTDRIVE.md.
"""
from .hub import ClientCommandError, Hub, HubError
from .scenario import REGISTRY, Runner, scenario
from .session import ScenarioFailed, ScenarioSkipped, Tandem
from .timeline import Entry, Match, Tail

__version__ = "1.0"
__all__ = ["ClientCommandError", "Entry", "Hub", "HubError", "Match", "REGISTRY", "Runner", "ScenarioFailed",
           "ScenarioSkipped", "Tail", "Tandem", "scenario", "__version__"]
