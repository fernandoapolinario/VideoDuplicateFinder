#!/usr/bin/env python3
"""
Video Duplicate Finder - Application Icon Generator
Generates a 256x256 PNG icon for the application
"""

from PIL import Image, ImageDraw, ImageFont
import os

def create_icon(output_path: str):
	"""Generate application icon"""

	# Create image with white background
	img = Image.new('RGB', (256, 256), color='white')
	draw = ImageDraw.Draw(img)

	# Colors
	primary_color = (49, 94, 202)      # Blue
	accent_color = (79, 70, 229)       # Purple
	success_color = (34, 160, 90)      # Green
	warning_color = (217, 119, 6)      # Orange
	gold_color = (255, 215, 0)         # Gold

	# Draw gradient-like background (approximated with rectangles)
	for i in range(256):
		# Gradient from primary to dark blue
		ratio = i / 256.0
		r = int(49 + (30 - 49) * ratio)
		g = int(94 + (58 - 94) * ratio)
		b = int(202 + (138 - 202) * ratio)
		draw.line([(0, i), (256, i)], fill=(r, g, b))

	# Draw border
	draw.rectangle([(10, 10), (246, 246)], outline=primary_color, width=2)

	# Draw three video frames
	frame_width = 70
	frame_height = 55
	spacing = 8

	# Frame positions
	frames = [
		(20, 50),      # Frame 1
		(20 + 70 + 8, 50 + 15),   # Frame 2
		(20 + 2*(70 + 8), 50)     # Frame 3
	]

	for x, y in frames:
		# Draw frame rectangle
		draw.rectangle([(x, y), (x + frame_width, y + frame_height)], 
					  fill='white', outline=accent_color, width=2)

		# Draw play button (triangle)
		play_points = [
			(x + 25, y + 15),
			(x + 25, y + 40),
			(x + 50, y + 27)
		]
		draw.polygon(play_points, fill=warning_color)

	# Draw checkmark circle (found duplicate indicator)
	check_circle = [(100, 130), (155, 185)]
	draw.ellipse(check_circle, fill=success_color)

	# Draw checkmark
	checkmark_color = 'white'
	draw.line([(112, 158), (118, 165)], fill=checkmark_color, width=3)
	draw.line([(118, 165), (143, 135)], fill=checkmark_color, width=3)

	# Draw lightning bolt (speed indicator)
	lightning_points = [
		(220, 20),
		(226, 35),
		(220, 38),
		(228, 50),
		(214, 42),
		(220, 40)
	]
	draw.polygon(lightning_points, outline=gold_color, width=2)

	# Draw text
	try:
		# Try to use a system font
		font_size = 10
		font = ImageFont.truetype("arial.ttf", font_size)
	except:
		# Fallback to default font
		font = ImageFont.load_default()

	text = "DUPLICATE"
	# Get text bounding box to center it
	bbox = draw.textbbox((0, 0), text, font=font)
	text_width = bbox[2] - bbox[0]
	text_x = (256 - text_width) // 2
	text_y = 215

	draw.text((text_x, text_y), text, fill='white', font=font)

	# Save as PNG
	img.save(output_path, 'PNG')
	print(f"✓ Icon created successfully!")
	print(f"  Saved to: {output_path}")

	# Get file info
	file_size = os.path.getsize(output_path)
	print(f"  Size: {file_size} bytes")
	print(f"  Format: PNG 256x256")

if __name__ == '__main__':
	output_path = os.path.join(
		os.path.dirname(__file__),
		'icon.png'
	)

	print("================================")
	print("Generating Application Icon")
	print("================================")
	print()

	try:
		create_icon(output_path)
		print()
		print("Done! Use this icon in your application.")
	except Exception as e:
		print(f"ERROR: {e}")
		exit(1)
