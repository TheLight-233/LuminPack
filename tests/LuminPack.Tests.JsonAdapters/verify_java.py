"""Verify the optional Java JSON adapters with the shared public DTO fixture."""

from hashlib import sha256
import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from urllib.error import HTTPError, URLError
from urllib.request import urlopen


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CENTRAL = "https://repo.maven.apache.org/maven2"
MIRROR = "https://maven-central.storage-download.googleapis.com/maven2"
ARTIFACTS = (
    ("com/fasterxml/jackson/core", "jackson-annotations", "2.21",
     "53ca085f4a150f703f49e1aabd935bd03b43e1ea3d55d135438292af22cef56b"),
    ("com/fasterxml/jackson/core", "jackson-core", "2.20.2",
     "61b85a41bbc333e6db3b7724d5a9ff5011ec5f9eb1cee41e622420bc6e0e4131"),
    ("com/fasterxml/jackson/core", "jackson-databind", "2.20.2",
     "119573fc6ceb25b26bb032bb5888e7fd8a4e933987968a388253a017dacb5e54"),
    ("tools/jackson/core", "jackson-core", "3.1.9",
     "dc6e0d853415795ada57874748af9bbe48ac20d402f8d327368569fa1732ddb6"),
    ("tools/jackson/core", "jackson-databind", "3.1.9",
     "925583a256e5be730f9b58b86c76f63ab25f26e1a43ff52544de60418653a229"),
    ("com/google/code/gson", "gson", "2.15.0",
     "96d3dd843dc2911de01cdabcd50064cb9e860353102a0a78c96fd833d396fc7d"),
    ("com/alibaba/fastjson2", "fastjson2", "2.0.66",
     "2d865acc55cf64c6db551ad6966f00a3029680f78c4db28b21f90da6758af326"),
)


def download(url, destination):
    with urlopen(url, timeout=30) as response, destination.open("wb") as output:
        shutil.copyfileobj(response, output)


def ensure_jar(jar, relative, digest):
    if jar.exists() and sha256(jar.read_bytes()).hexdigest() == digest:
        return
    with TemporaryDirectory(dir=jar.parent, prefix="download-") as staging:
        temporary = Path(staging) / jar.name
        try:
            download(f"{CENTRAL}/{relative}", temporary)
        except (URLError, TimeoutError) as error:
            if isinstance(error, HTTPError) and error.code not in (408, 429, 500, 502, 503, 504):
                raise
            print(f"Maven Central unavailable for {jar.name} ({error}), trying Google mirror", flush=True)
            download(f"{MIRROR}/{relative}", temporary)
        if sha256(temporary.read_bytes()).hexdigest() != digest:
            raise ValueError(f"SHA-256 mismatch for {jar.name}")
        temporary.replace(jar)


def main():
    work = ROOT / ".tmp" / "java-json-adapters"
    work.mkdir(parents=True, exist_ok=True)
    jars = []
    for group, name, version, digest in ARTIFACTS:
        jar = work / f"{name}-{version}.jar"
        ensure_jar(jar, f"{group}/{name}/{version}/{jar.name}", digest)
        jars.append(str(jar))

    java = ROOT / "src" / "ports" / "java" / "LuminPack.Java" / "src"
    adapters = ("jackson", "jackson3", "gson", "fastjson2")
    sources = [source for adapter in adapters for source in sorted((java / adapter).rglob("*.java"))]
    sources.append(HERE / "Java" / "JsonContractChecks.java")
    with TemporaryDirectory(dir=work, prefix="classes-") as classes:
        subprocess.run(["javac", "--release", "17", "-encoding", "UTF-8", "-cp", os.pathsep.join(jars),
                        "-d", classes, *sources], check=True)
        subprocess.run(["java", "-cp", os.pathsep.join([classes, *jars]), "JsonContractChecks",
                        HERE / "Fixtures" / "public-envelope.json"], check=True)


if __name__ == "__main__":
    main()
