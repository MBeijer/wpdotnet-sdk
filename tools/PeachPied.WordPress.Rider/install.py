"""Install the local build and register its file-based Rider update source."""
import os
from pathlib import Path
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile


def replace(path, contents):
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as stream:
        stream.write(contents)
    os.replace(stream.name, path)


def child(parent, tag, **attrs):
    for item in parent.findall(tag):
        if all(item.get(key) == value for key, value in attrs.items()):
            return item
    return ET.SubElement(parent, tag, attrs)


def settings(filename, component):
    path = profile / 'options' / filename
    xml = ET.parse(path, parser=ET.XMLParser(target=ET.TreeBuilder(insert_comments=True))).getroot() \
        if path.exists() else ET.Element('application')
    documents[path] = xml
    return child(xml, 'component', name=component)


profile = Path(sys.argv[1]).resolve()
out = Path(sys.argv[2])
name = sys.argv[3]
descriptor = ET.parse('plugin.xml').getroot()
plugin_id = descriptor.findtext('id')
version = descriptor.findtext('version')
repository = profile / 'peachpied-repository'
manifest = repository / 'updatePlugins.xml'
archive = repository / f'{name}-{version}.zip'
documents = {}
updates = settings('updates.xml', 'UpdatesConfigurable')
sources = settings('pluginUpdateSources.xml', 'PluginUpdateSources')
entry = child(child(sources, 'sources'), 'entry', pluginId=plugin_id)
source = child(entry, 'updateSource')
if source.get('host') not in (None, manifest.as_uri()):
    sys.exit('This plugin already has a different update source. No changes made.')
child(child(updates, 'pluginHosts'), 'item', value=manifest.as_uri())
source.attrib.update(host=manifest.as_uri(), isMarketplace='false', isNightlyRepository='false')

plugins = ET.Element('plugins')
plugin = ET.SubElement(plugins, 'plugin', id=plugin_id, version=version, url=archive.as_uri())
for tag in ('name', 'vendor', 'idea-version'):
    plugin.append(descriptor.find(tag))
files = [Path('lib', name + '.jar'), Path('dotnet', 'Devsense.PHP.Parser.dll')]
files.extend(Path('dotnet', name + ext) for ext in ('.dll', '.pdb', '.deps.json', '.runtimeconfig.json'))
repository.mkdir(mode=0o700, exist_ok=True)
with tempfile.NamedTemporaryFile(dir=repository, delete=False) as stream:
    with zipfile.ZipFile(stream, 'w', compression=zipfile.ZIP_DEFLATED) as package:
        for file in files:
            package.write(out / file.name, str(name / file))
os.replace(stream.name, archive)
replace(manifest, ET.tostring(plugins, encoding='utf-8'))
for file in files:
    replace(profile / 'plugins' / name / file, (out / file.name).read_bytes())
for path, xml in documents.items():
    ET.indent(xml)
    replace(path, ET.tostring(xml, encoding='utf-8'))
print(f'Installed {name} {version}. Restart Rider to load it. Update source: {manifest.as_uri()}')
