import os
import sys
import json
import argparse
import datetime
import shutil
import re

def get_base_name(filename):
    """
    Extract the base name from a filename using the pattern '[BaseName] [Revision]'.
    Returns the string before the first '[' if present, otherwise None.
    """
    match = re.match(r'^(.*?)\s*\[', filename)
    if match:
        return match.group(1).strip()
    return None

def scan_revisions(args):
    target_dir = args.dir
    target_date_str = args.date
    output_file = args.output

    if not os.path.isdir(target_dir):
        print(f"Error: Directory '{target_dir}' does not exist.")
        sys.exit(1)

    try:
        target_date = datetime.datetime.strptime(target_date_str, "%Y-%m-%d").date()
    except ValueError:
        print(f"Error: Invalid date format '{target_date_str}'. Please use YYYY-MM-DD.")
        sys.exit(1)

    # Dictionary to hold files grouped by base_name
    # Structure: { base_name: { 'new_files': [], 'old_files': [] } }
    grouped_files = {}

    for entry in os.scandir(target_dir):
        if entry.is_file():
            mod_time = datetime.datetime.fromtimestamp(entry.stat().st_mtime)
            mod_date = mod_time.date()
            
            base_name = get_base_name(entry.name)
            if not base_name:
                continue

            if base_name not in grouped_files:
                grouped_files[base_name] = {'new_files': [], 'old_files': []}

            file_info = {
                'name': entry.name,
                'path': entry.path,
                'modified': mod_time.isoformat()
            }

            if mod_date == target_date:
                grouped_files[base_name]['new_files'].append(file_info)
            elif mod_date < target_date:
                grouped_files[base_name]['old_files'].append(file_info)

    # Filter only groups that have AT LEAST ONE new file and AT LEAST ONE old file
    files_to_move = []
    report = []

    for base_name, group in grouped_files.items():
        if len(group['new_files']) > 0 and len(group['old_files']) > 0:
            report.append({
                'base_name': base_name,
                'new_files': [f['name'] for f in group['new_files']],
                'old_files_to_archive': [f['name'] for f in group['old_files']]
            })
            for old_file in group['old_files']:
                files_to_move.append(old_file['path'])

    result = {
        'target_date': target_date_str,
        'groups_found': len(report),
        'total_files_to_archive': len(files_to_move),
        'report': report,
        'files_to_move': files_to_move
    }

    with open(output_file, 'w', encoding='utf-8') as f:
        json.dump(result, f, indent=2, ensure_ascii=False)

    print(f"Scan complete. Found {len(files_to_move)} old revisions to archive.")
    print(f"Results written to: {output_file}")


def move_revisions(args):
    target_dir = args.dir
    input_file = args.input
    output_file = args.output

    if not os.path.isdir(target_dir):
        print(f"Error: Target directory '{target_dir}' does not exist.")
        sys.exit(1)

    ss_dir = os.path.join(target_dir, "ss")
    if not os.path.isdir(ss_dir):
        print(f"Error: Archive directory '{ss_dir}' does not exist. Please create it first.")
        sys.exit(1)

    if not os.path.isfile(input_file):
        print(f"Error: Input file '{input_file}' does not exist.")
        sys.exit(1)

    with open(input_file, 'r', encoding='utf-8') as f:
        data = json.load(f)

    files_to_move = data.get('files_to_move', [])
    
    moved = []
    skipped = []

    for file_path in files_to_move:
        if not os.path.isfile(file_path):
            skipped.append({'path': file_path, 'reason': 'File not found'})
            continue
            
        file_name = os.path.basename(file_path)
        dest_path = os.path.join(ss_dir, file_name)
        
        try:
            shutil.move(file_path, dest_path)
            moved.append(file_name)
        except Exception as e:
            skipped.append({'path': file_path, 'reason': str(e)})
            print(f"Warning: Could not move '{file_name}'. Reason: {e}")

    result = {
        'total_attempted': len(files_to_move),
        'total_moved': len(moved),
        'total_skipped': len(skipped),
        'moved_files': moved,
        'skipped_files': skipped
    }

    with open(output_file, 'w', encoding='utf-8') as f:
        json.dump(result, f, indent=2, ensure_ascii=False)

    print(f"Move complete. Successfully moved {len(moved)} files. Skipped {len(skipped)} files.")
    print(f"Results written to: {output_file}")


def main():
    parser = argparse.ArgumentParser(description="Archive older revisions of drawing files.")
    subparsers = parser.add_subparsers(dest="command", required=True)

    # Subcommand: scan
    scan_parser = subparsers.add_parser("scan", help="Scan directory for old revisions of recently updated files.")
    scan_parser.add_argument("--dir", required=True, help="Target directory to scan")
    scan_parser.add_argument("--date", required=True, help="Date the new files were modified (YYYY-MM-DD)")
    scan_parser.add_argument("--output", required=True, help="JSON file to save the scan report")

    # Subcommand: move
    move_parser = subparsers.add_parser("move", help="Move the old revisions to the 'ss' folder.")
    move_parser.add_argument("--dir", required=True, help="Target directory (containing the 'ss' folder)")
    move_parser.add_argument("--input", required=True, help="JSON file generated by the 'scan' command")
    move_parser.add_argument("--output", required=True, help="JSON file to save the move results")

    args = parser.parse_args()

    if args.command == "scan":
        scan_revisions(args)
    elif args.command == "move":
        move_revisions(args)

if __name__ == "__main__":
    main()
