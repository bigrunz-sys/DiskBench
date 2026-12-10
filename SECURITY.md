# Security

If you find a security problem in DiskBench, please report it privately: go to the **Security** tab of this repository and click **Report a vulnerability**. Please don't open a public issue for it.

Things I especially want to hear about:

- anything that could make DiskBench write to, move or delete user data
- a way to make the Linux root helper (`linux/diskbench/helper.py`) run something outside its fixed list of commands
- any network traffic from DiskBench that the user didn't start by clicking a link

Only the latest release gets fixes.
