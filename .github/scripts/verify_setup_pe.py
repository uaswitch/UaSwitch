"""Check the built Setup PE headers and embedded execution manifest."""

import sys
import xml.etree.ElementTree as ET

import pefile


path = sys.argv[1]
pe = pefile.PE(path, fast_load=False)
if pe.FILE_HEADER.Machine != 0x14C:
    raise ValueError("expected PE32/I386")
if pe.OPTIONAL_HEADER.Magic != 0x10B:
    raise ValueError("expected PE32 optional header")
if pe.OPTIONAL_HEADER.Subsystem != 2:
    raise ValueError("expected Windows GUI subsystem")

resource_entries = getattr(pe, "DIRECTORY_ENTRY_RESOURCE", None)
if resource_entries is None:
    raise ValueError("PE resources missing")
manifest_entries = [
    entry
    for entry in resource_entries.entries
    if entry.id == pefile.RESOURCE_TYPE["RT_MANIFEST"]
]
if not manifest_entries:
    raise ValueError("RT_MANIFEST resource missing")

manifests = []
image = pe.get_memory_mapped_image()
for entry in manifest_entries:
    for name in entry.directory.entries:
        for language in name.directory.entries:
            data_entry = language.data.struct
            manifest_bytes = image[
                data_entry.OffsetToData : data_entry.OffsetToData + data_entry.Size
            ]
            manifests.append(ET.fromstring(manifest_bytes))

execution_levels = [
    node
    for manifest in manifests
    for node in manifest.iter()
    if node.tag.rsplit("}", 1)[-1] == "requestedExecutionLevel"
]
if not execution_levels:
    raise ValueError("requestedExecutionLevel is missing from manifest")
for node in execution_levels:
    if node.attrib.get("level") != "asInvoker":
        raise ValueError("every requestedExecutionLevel must have level=\"asInvoker\"")
    if node.attrib.get("uiAccess") != "false":
        raise ValueError("every requestedExecutionLevel must have uiAccess=\"false\"")

print("PE32 GUI and asInvoker manifest: PASS")
