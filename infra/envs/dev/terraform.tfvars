environment = "dev"

# First image to run. The CI pipeline deploys newer images by digest after this (ADR 0004).
# No image exists under this name until CI has run on main with the new IMAGE_NAME. Then
# replace the placeholder with the digest from that run's summary. plan works with the
# placeholder; apply needs the real digest.
container_image = "ghcr.io/iangchan/contractdemo@sha256:REPLACE_WITH_DIGEST_FROM_FIRST_CI_RUN"

# Entra object ID of the SQL admin (you). An identifier, not a secret.
# Find it with: az ad signed-in-user show --query id -o tsv
sql_admin_object_id = "981979b2-7486-4f1f-8fa3-379426b3f5c2"
