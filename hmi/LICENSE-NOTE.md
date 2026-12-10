# Licensing of the HMI part

The operator screen is built on **AdvancedHMI**, which is distributed under the GNU General
Public License (GPL). That has practical consequences for this repository:

1. If you publish the HMI project, publish it **whole**: the complete AdvancedHMI solution as
   it came in the download, with its original license file and copyright notices left intact,
   plus the changes made here (`MainForm.vb`, `MainForm.Designer.vb`, `MainForm.resx`).
2. Put a copy of the GPL license text that ships with your AdvancedHMI download in this folder
   as `LICENSE`. Do not retype it from memory.
3. The digital twin in `../twin` is a separate program that talks to the HMI only over Modbus
   TCP, and it carries its own MIT license. Mixing licenses between the two folders is fine as
   long as each folder says clearly which applies. If you want a simpler story, license the
   whole repository under GPL-3.0 instead.

This note is a plain-language summary, not legal advice. If the licensing question matters
(for example, you plan to use this commercially), read the license text itself or ask someone
qualified.
