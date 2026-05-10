from setuptools import setup, find_packages
setup(
    name="nexvoice-bot-sdk",
    version="1.0.0",
    description="Official NexVoice Bot SDK for Python",
    packages=find_packages(),
    python_requires=">=3.11",
    install_requires=["aiohttp>=3.9"],
)
