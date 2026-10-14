import re
import sys
import json
import argparse

class MessagesLogParser:
    def __init__(self):
        self.pattern = re.compile(r"^([\d,]+)\t([CS]>[CS])\t(\d+)\t([0-9A-F]+)\t([^\t]+)\t(.*)$")
        self.entity_patterns = [
            re.compile(r"PlayerID=(\d+)"),
            re.compile(r"CharacterGuid=(\d+)")
        ]
    
    def parse_entities(self, filepath):
        entities = set()
        with open(filepath, 'r', encoding='utf-8', errors='ignore') as f:
            for line in f:
                match = self.pattern.match(line.strip())
                if match:
                    payload = match.group(6)
                    for pat in self.entity_patterns:
                        m = pat.search(payload)
                        if m:
                            entities.add(m.group(1))
        return entities

class ServerLogParser:
    def __init__(self):
        self.pattern = re.compile(r"^\[(.*?)\]\s+\[(.*?)\]\s+\[(.*?)\]\s+(.*)$")
        self.entity_patterns = [
            re.compile(r"Character=(\d+)"),
            re.compile(r"Guid (\d+)"),
            re.compile(r"Entity \d+ Base (\d+)")
        ]
        
    def parse_entities(self, filepath):
        entities = set()
        with open(filepath, 'r', encoding='utf-8', errors='ignore') as f:
            for line in f:
                match = self.pattern.match(line.strip())
                if match:
                    payload = match.group(4)
                    for pat in self.entity_patterns:
                        m = pat.search(payload)
                        if m:
                            entities.add(m.group(1))
                else:
                    # sometimes game logs without standard prefix
                    for pat in self.entity_patterns:
                        m = pat.search(line)
                        if m:
                            entities.add(m.group(1))
        return entities

class ClientConsoleLogParser:
    def __init__(self):
        self.entity_pattern = re.compile(r"character (0x[0-9a-fA-F]+)")
        self.url_entity_pattern = re.compile(r"/characters/(\d+)/")
        
    def parse_entities(self, filepath):
        entities = set()
        with open(filepath, 'r', encoding='utf-8', errors='ignore') as f:
            for line in f:
                m1 = self.entity_pattern.search(line)
                if m1:
                    entities.add(str(int(m1.group(1), 16)))
                m2 = self.url_entity_pattern.search(line)
                if m2:
                    entities.add(m2.group(1))
        return entities

def analyze_drifts(msg_entities, srv_entities, cli_entities):
    all_entities = msg_entities | srv_entities | cli_entities
    
    drift = {}
    for e in all_entities:
        drift[e] = {
            "in_messages": e in msg_entities,
            "in_server": e in srv_entities,
            "in_client": e in cli_entities
        }
        
    # Summarize
    summary = {
        "matched": [e for e, v in drift.items() if (v["in_messages"] and v["in_server"]) or (v["in_client"] and v["in_server"])],
        "in_messages_only": [e for e, v in drift.items() if v["in_messages"] and not v["in_server"] and not v["in_client"]],
        "in_server_only": [e for e, v in drift.items() if v["in_server"] and not v["in_messages"] and not v["in_client"]],
        "in_client_only": [e for e, v in drift.items() if v["in_client"] and not v["in_server"] and not v["in_messages"]]
    }
    return summary

def main():
    parser = argparse.ArgumentParser(description="Dual-Log Correlation Analyzer")
    parser.add_argument("--messages", help="Path to messages.log", default="")
    parser.add_argument("--server", help="Path to server log", default="")
    parser.add_argument("--client", help="Path to client console log", default="")
    
    args = parser.parse_args()
    
    if not (args.messages or args.server or args.client):
        print("Usage: log_analyzer.py [--messages <messages.log>] [--server <server.log>] [--client <client_console.log>]")
        return
    
    msg_entities = set()
    srv_entities = set()
    cli_entities = set()
    
    if args.messages:
        print(f"Parsing {args.messages} ...")
        msg_entities = MessagesLogParser().parse_entities(args.messages)
        print(f"Found {len(msg_entities)} unique entities in messages log.")
        
    if args.server:
        print(f"Parsing {args.server} ...")
        srv_entities = ServerLogParser().parse_entities(args.server)
        print(f"Found {len(srv_entities)} unique entities in server log.")
        
    if args.client:
        print(f"Parsing {args.client} ...")
        cli_entities = ClientConsoleLogParser().parse_entities(args.client)
        print(f"Found {len(cli_entities)} unique entities in client log.")
        
    drift = analyze_drifts(msg_entities, srv_entities, cli_entities)
    print("State Drift Analysis:")
    print(json.dumps(drift, indent=2))

if __name__ == "__main__":
    main()
