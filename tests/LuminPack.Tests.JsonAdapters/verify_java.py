"""Verify the optional Java JSON adapters with the shared public DTO fixture."""

import os
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from urllib.request import urlopen


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
CENTRAL = "https://repo.maven.apache.org/maven2"
ARTIFACTS = (
    ("com/fasterxml/jackson/core", "jackson-annotations", "2.21"),
    ("com/fasterxml/jackson/core", "jackson-core", "2.20.2"),
    ("com/fasterxml/jackson/core", "jackson-databind", "2.20.2"),
    ("tools/jackson/core", "jackson-core", "3.1.9"),
    ("tools/jackson/core", "jackson-databind", "3.1.9"),
    ("com/google/code/gson", "gson", "2.15.0"),
    ("com/alibaba/fastjson2", "fastjson2", "2.0.66"),
)


def main():
    work = ROOT / ".tmp" / "java-json-adapters"
    work.mkdir(parents=True, exist_ok=True)
    jars = []
    for group, name, version in ARTIFACTS:
        jar = work / f"{name}-{version}.jar"
        if not jar.exists():
            with TemporaryDirectory(dir=work, prefix="download-") as staging:
                temporary = Path(staging) / jar.name
                with urlopen(f"{CENTRAL}/{group}/{name}/{version}/{jar.name}", timeout=30) as response:
                    with temporary.open("wb") as output:
                        shutil.copyfileobj(response, output)
                temporary.replace(jar)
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
