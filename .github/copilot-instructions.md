# Copilot Instructions

## Project Guidelines
- For temperature history storage, store timestamps in UTC and store the TimeZoneId separately so local time can be calculated later.
- For temperature history, keep one averaged value per hour, but calculate daily min/max/avg from all minute samples collected during the day.