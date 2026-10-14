"""Native prod1962 argument contract: every option is a single --key=value token."""
from pathlib import Path

from Tools.testdrive.launcher import Stack


def test_native_client_options_use_equals_and_preserve_spaces():
    stack = Stack(root=Path("."), host="127.0.0.1", port=4501, token="test-token",
                  client_args=("--account=Release Tester",))
    assert stack.client_argv(Path("Game"))[1:] == [
        "--host=127.0.0.1", "--queue=Open World",
        "--testdrive=http://127.0.0.1:4501", "--testdrive_token=test-token",
        "--account=Release Tester",
    ]


def test_native_client_options_omit_queue_when_disabled():
    argv = Stack(root=Path("."), queue=None, token="test-token").client_argv(Path("Game"))
    assert not any(arg.startswith("--queue=") for arg in argv)
