cd ..
docker build -t ghcr.io/smartstore/smartstore-windows -f Nano.Dockerfile .
exitcode=$?
echo 'Press enter to exit...'; read dummy; exit "$exitcode"