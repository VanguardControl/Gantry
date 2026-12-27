-- A login that the system encrypted for this user. Then Token is empty and Expires is long past, so that a version from before this
-- asks to log in again instead of sending something it can't read to the account service.
ALTER TABLE Login ADD COLUMN ProtectedToken TEXT;
ALTER TABLE Login ADD COLUMN ProtectedExpires DATETIME;
