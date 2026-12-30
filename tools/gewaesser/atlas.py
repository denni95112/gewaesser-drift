#!/usr/bin/env python3
"""Packs the tidal current atlas of the BSH for the East Frisian coast: atlas.py <folder with the text files> <target.bin.gz>. Needs numpy.

Source: https://gdi.bsh.de/en/data/Tidal-currents-German-coastal-waters-and-neighbouring-regions.zip, dl-de/by-2-0.
Target: columns, rows, hours, types (4 x int32), first longitude and latitude, steps (4 x float64), then for every hour from 6 h before to 6 h after
high water at Helgoland, every type (mean, spring, neap) and every cell from south to north: speed to the east and to the north in 2 cm/s (int8), -128 = land.
"""
import glob, gzip, re, struct, sys
import numpy as np

WEST, EAST, SOUTH, NORTH = 6.18, 8.4, 53.23, 54.1
cells = {}
for name in glob.glob(f"{sys.argv[1]}/Gezeitenstrom_Kueste_*.txt"):
    sign, hour = re.search(r"(plusminus|minus|plus)_(\d)", name).groups()
    hour = int(hour) * (-1 if sign == "minus" else 1)
    for line in open(name, encoding="latin-1"):
        try:
            values = [float(part) for part in line.split()]
        except ValueError:
            continue
        if len(values) == 8 and WEST < values[0] < EAST and SOUTH < values[1] < NORTH:
            cells.setdefault((values[0], values[1]), {})[hour] = values[2:]
longitudes, latitudes = sorted({cell[0] for cell in cells}), sorted({cell[1] for cell in cells})
step = lambda values: (values[-1] - values[0]) / (len(values) - 1)
data = np.full((13, 3, len(latitudes), len(longitudes), 2), -128, np.int8)
for (longitude, latitude), hours in cells.items():
    x, y = round((longitude - longitudes[0]) / step(longitudes)), round((latitude - latitudes[0]) / step(latitudes))
    for hour, values in hours.items():
        for kind in range(3):
            speed, direction = values[2 * kind] * 1852 / 3600, np.radians(values[2 * kind + 1])
            data[hour + 6, kind, y, x] = np.clip(np.round(np.array([np.sin(direction), np.cos(direction)]) * speed / 0.02), -127, 127)
with gzip.open(sys.argv[2], "wb", 9) as file:
    file.write(struct.pack("<4i4d", len(longitudes), len(latitudes), 13, 3, longitudes[0], latitudes[0], step(longitudes), step(latitudes)))
    file.write(data.tobytes())
print(len(cells), "cells", len(longitudes), "x", len(latitudes))
