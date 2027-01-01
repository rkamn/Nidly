# Nidly

Nidly is an ASP.NET Core MVC movie-rental demo with MySQL-backed movies, customers, coupons, and ticket bookings.

## Run on macOS

Install the .NET 10 SDK from [Microsoft's .NET download page](https://dotnet.microsoft.com/download/dotnet/10.0). If you installed it into `$HOME/.dotnet`, add that directory to your shell path:

```sh
export PATH="$HOME/.dotnet:$PATH"
```

Store the MySQL connection string and Razorpay test keys in the .NET user-secrets store (outside the repository):

```sh
dotnet user-secrets set "ConnectionStrings:Nidly" "Server=127.0.0.1;Port=3306;Database=Movie_Rental_System;User ID=root;Password=YOUR_LOCAL_MYSQL_PASSWORD;" --project Nidly/Nidly.csproj
dotnet user-secrets set "RAZORPAY_KEY_ID" "rzp_test_YOUR_KEY_ID" --project Nidly/Nidly.csproj
dotnet user-secrets set "RAZORPAY_KEY_SECRET" "YOUR_RAZORPAY_TEST_SECRET" --project Nidly/Nidly.csproj
dotnet user-secrets set "NIDLY_ADMIN_USERNAME" "admin" --project Nidly/Nidly.csproj
dotnet user-secrets set "NIDLY_ADMIN_PASSWORD" "admin" --project Nidly/Nidly.csproj
```

### Start the server

1. Open Terminal and change to the repository root (the folder containing `Nidly.sln`).
2. Run the app in Development so it loads the local user-secrets:

```sh
export ASPNETCORE_ENVIRONMENT=Development
ASPNETCORE_URLS=http://localhost:5050 \
dotnet run --project Nidly/Nidly.csproj
```

3. Wait until the terminal shows that the app is listening on `http://localhost:5050`.
4. Open [http://localhost:5050/Account/Login](http://localhost:5050/Account/Login) in a browser.

For a shared or production database, create a restricted MySQL application user instead of using `root`.

Use these local demo credentials:

| Login field | Value |
| --- | --- |
| Login URL | `http://localhost:5050/Account/Login` |
| Username | `admin` |
| Password | `admin` |

The app redirects unauthenticated visits to the login page.

### Stop the server

- If the server is still running in the foreground, return to the Terminal where `dotnet run` is running and press **Ctrl+C**.
- If the terminal was closed or the server was started in the background, find the process listening on port 5050:

```sh
lsof -nP -iTCP:5050 -sTCP:LISTEN
```

Then stop the listed process by replacing `<PID>` with its process ID:

```sh
kill <PID>
```

> `admin` / `admin` is intentionally a local demo credential. Do not use it outside a private development machine. Set a strong password through `NIDLY_ADMIN_PASSWORD` before exposing the app to a network.

## Features

| Page | URL | Description |
| --- | --- | --- |
| Home | `/` | Starter home page |
| About | `/Home/About` | About page |
| Contact | `/Home/Contact` | Contact page |
| Movies | `/Movies` | Movies loaded from MySQL, with ticket-booking links |
| Customer account | `/Account/Register` | Register with name, mobile number, username, and password |
| Book tickets | `/Bookings/Create` | Signed-in customers choose a show and seats, apply a coupon, pay in Razorpay test mode, then view their ticket |
| My tickets | `/CustomerPortal` | Customer-only ticket history and cancellation before showtime |
| Admin dashboard | `/Admin` | View customer/ticket totals and amount received; manage customers, counters, auditoriums, and shows |
| Counter accounts | `/Admin/Counters` | Create staff logins and independently grant booking, cancellation, and active-account permissions |
| Auditoriums | `/Admin/Auditoriums` | Add auditoriums and configure rows and seats per row |
| Shows | `/Showtimes` | Schedule shows in an auditorium and manage each upcoming show's 2D or 3D format |
| Counter booking | `/Bookings/Create?counter=true` | Authorized counter staff record a walk-up ticket and whether cash or an online payment was collected |
| Cancel ticket | `/Bookings/Cancel` | Admins and counters with cancellation permission cancel before showtime; paid amounts are flagged for manual refund |
| Random movie | `/Movies/Random` | Sample movie and associated customers |
| Customers | `/Customers` | Admin-only customer directory |
| Customer details | `/Customers/Details/1` | Admin view or the signed-in customer's own profile |

Admin credentials are read from .NET configuration keys `NIDLY_ADMIN_USERNAME` and `NIDLY_ADMIN_PASSWORD`, supplied locally through user-secrets or as environment variables. Customer accounts are self-registered; counter accounts and their permissions are managed by an admin. Customer and counter passwords are stored as password hashes. No password is stored in source code. Sign-out is available in the navigation bar.

## Data and database

Nidly connects to the MySQL database named `Movie_Rental_System` using the `ConnectionStrings:Nidly` .NET configuration value (locally stored through user-secrets for Development). On startup it creates the `Movies`, `Customers`, `Coupons`, `TicketBookings`, `Showtimes`, `ShowtimeSeats`, `TicketPaymentDetails`, `CinemaAccounts`, and `Auditoriums` tables if missing. It adds required booking/account columns to existing tables when missing and assigns unique ticket numbers to existing payment records. It seeds sample movies, customers, `NEWYEAR2027`, `NEWYEAR1` (100% off), the default `Audi 1`, and upcoming sample shows with 40 seats per show without overwriting existing rows. Other incompatible existing table schemas require manual migration.

Sample showtimes are at 6:30 PM and 9:30 PM India time and default to 2D. Admins can schedule new shows in an active auditorium and set each upcoming show to 2D or 3D; the format is locked after an active booking or ticket exists. Open seats appear green, booked seats yellow, and temporarily held seats amber; unavailable seats cannot be selected, and the booking transaction rejects seats that became unavailable. Each booking is limited to 40 seats; seats are held for 15 minutes during online checkout. Customer bookings are linked to the signed-in customer's profile and mobile number. Counter sales record cash or an already-collected online payment; counter online entries are manual receipts and do not call Razorpay. The sample ticket price is ₹5 per person. `NEWYEAR1` gives 100% off through January 31, 2027 and issues the ticket without opening Razorpay checkout; `NEWYEAR2027` gives 27% off through the same date.

Admins and counters with cancellation permission can cancel a ticket before its showtime. Customers can cancel their own tickets before showtime from `/CustomerPortal`. Seats are released; any refund for a paid ticket is marked for manual handling and is not automatically sent through Razorpay.

Each ticket includes a QR code that opens its ticket page; a `localhost` QR only works on the machine running Nidly. Download ticket saves a PNG image of the complete ticket for attaching manually in WhatsApp, Gmail, or another app; repeated downloads are numbered to avoid replacing an earlier copy. It does not send a ticket URL.

Razorpay is restricted to test keys (`rzp_test_...`). The app creates orders server-side, verifies Razorpay’s signature and captured-payment status, then marks seats sold and issues a printable ticket containing the movie, customer, showtime, seats, person count, and paid amount. The 100%-off `NEWYEAR1` coupon issues a free ticket directly without creating a Razorpay order. The print-to-PDF filename uses `<mobileNumber>-<movieName>-ticket-<8-digit-number>`; the number is unique and stored with the payment record. Nidly does not store card details or use live payment keys. The `NEWYEAR2027` coupon gives 27% off through January 31, 2027; coupon validity and totals are checked server-side.

Do not commit `.env` files or put the Razorpay secret in frontend configuration. In deployed environments, provide `RAZORPAY_KEY_ID` and `RAZORPAY_KEY_SECRET` as server-side environment variables; local Development uses .NET user-secrets.

For anything beyond local development, create a restricted MySQL application user instead of connecting as `root`, configure live payment credentials only after a separate production review, and add payment webhooks/refund handling.

## Technology

- ASP.NET Core MVC on .NET 10
- MySQL access through MySqlConnector
- Razorpay test-mode order and payment verification
- Cookie authentication with admin, customer, and counter roles
- Bootstrap and jQuery assets served from the existing `Content`, `Scripts`, and `fonts` folders
- Runs locally on macOS, Windows, and Linux with the .NET 10 SDK
