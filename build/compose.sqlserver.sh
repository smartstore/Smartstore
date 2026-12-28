cd "$(dirname "$0")/.." || exit 1
. ./build/compose.env.sh
docker-compose -f docker-compose.sqlserver.yml up -d
echo 'Press enter to exit...'; read dummy;