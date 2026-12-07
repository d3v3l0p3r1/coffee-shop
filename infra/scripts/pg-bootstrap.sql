-- One-time database bootstrap (T11). Normally done by the `job-coffeeshop-pg-bootstrap` Container Apps job
-- (`CoffeeShop.Host bootstrap-db --principal id-coffeeshop-host`), which runs these statements as the
-- `id-coffeeshop-pgadmin` Entra administrator from inside the VNet. Kept here for reference and manual recovery.

-- In database `postgres`, connected as an Entra administrator:
SELECT * FROM pgaadauth_create_principal('id-coffeeshop-host', false, false);

-- Grants are per database: CONNECT to log in, CREATE so `migrate` can create the module schemas
-- (catalog, ordering, payments, ...); the host role then owns them.
GRANT CONNECT, CREATE, TEMPORARY ON DATABASE coffeeshop TO "id-coffeeshop-host";
